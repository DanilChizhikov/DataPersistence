using System;
using System.IO;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace DTech.DataPersistence.Editor
{
	internal static class SaveWriter
	{
		private const string LogPrefix = "[DataPersistence]";
		private static readonly UTF8Encoding _strictUtf8 = new UTF8Encoding(true, true);

		// Read the exact version that the user will be asked to overwrite.
		public static bool TryReadCurrent(SaveRecord record, out string raw, out string error)
		{
			raw = null;
			error = null;
			try
			{
				if (record.Source == SaveSource.File)
				{
					using var stream = new FileStream(record.WritePath, FileMode.Open, FileAccess.Read, FileShare.Read);
					raw = ReadFile(stream);
				}
				else if (PlayerPrefs.HasKey(record.Key))
				{
					raw = PlayerPrefs.GetString(record.Key, null);
					if (raw == null)
					{
						error = "The current PlayerPrefs key is not a string. Refresh the inspector.";
						return false;
					}
				}
			}
			catch (FileNotFoundException)
			{
				// A missing save is a valid snapshot; recreation requires confirmation.
			}
			catch (DirectoryNotFoundException)
			{
				// Same as a missing file.
			}
			catch (Exception exception)
			{
				error = exception.Message;
				return false;
			}

			return true;
		}

		public static bool TryWrite(SaveRecord record, string content, out string error, bool allowRecreate = false, string expectedCurrent = null)
		{
			if (record == null)
			{
				error = "No save selected.";
				return false;
			}

			if (!record.CanEdit)
			{
				error = "This save is read-only. A matching editable SaveInspectorProvider is required.";
				return false;
			}

			var context = new SaveInspectorContext(record.Source, record.Key, record.Location, content);
			if (!SaveInspectorProviders.TryResolve(context, out SaveInspectorProvider provider, out error))
			{
				return false;
			}

			if (provider.GetType() != record.Provider.GetType())
			{
				error = "Editing cannot change the save's provider.";
				return false;
			}

			if (!SaveEnvelopeParser.TryParse(record.Provider, context, out SaveEntity entity, out error))
			{
				return false;
			}

			try
			{
				if (record.Source == SaveSource.File)
				{
					if (!TryWriteFile(record, content, allowRecreate, expectedCurrent ?? record.RawContent, out error))
					{
						return false;
					}

					record.DiskTicksUtcSnapshot = File.GetLastWriteTimeUtc(record.WritePath).Ticks;
					record.DiskTimestamp = File.GetLastWriteTime(record.WritePath);
				}
				else
				{
					bool exists = PlayerPrefs.HasKey(record.Key);
					if (exists)
					{
						if (allowRecreate)
						{
							error = "A save was created since confirmation. Refresh the inspector.";
							return false;
						}

						if (!ValidateCurrent(record, PlayerPrefs.GetString(record.Key, null), expectedCurrent ?? record.RawContent, out error))
						{
							return false;
						}
					}
					else if (!allowRecreate)
					{
						error = "The save no longer exists. Confirm recreation before writing.";
						return false;
					}

					PlayerPrefs.SetString(record.Key, content);
					PlayerPrefs.Save();
				}
			}
			catch (Exception exception)
			{
				error = exception.Message;
				return false;
			}

			record.RawContent = content;
			record.ContentLoaded = true;
			record.SizeBytes = System.Text.Encoding.UTF8.GetByteCount(content);

			record.ApplyEnvelope(entity);

			error = null;
			return true;
		}

		public static bool TryDelete(SaveRecord record, out string error)
		{
			if (record == null)
			{
				error = "No save selected.";
				return false;
			}

			if (!record.CanEdit)
			{
				error = "This save is read-only or its key is unverified.";
				return false;
			}

			try
			{
				if (record.Source == SaveSource.File)
				{
					return TryDeleteFile(record, out error);
				}
				else if (PlayerPrefs.HasKey(record.Key))
				{
					if (!ValidateCurrent(record, PlayerPrefs.GetString(record.Key, null), record.RawContent, out error))
					{
						return false;
					}

					PlayerPrefs.DeleteKey(record.Key);
					PlayerPrefs.Save();
				}
			}
			catch (Exception exception)
			{
				error = exception.Message;
				return false;
			}

			error = null;
			return true;
		}

		internal static bool TryDeleteFile(SaveRecord record, out string error, Action<string> onQuarantined = null)
		{
			if (record == null || record.Source != SaveSource.File || !record.CanEdit)
			{
				error = "This file save is read-only.";
				return false;
			}

			string source = Path.GetFullPath(record.WritePath);
			string quarantine = Path.Combine(Path.GetDirectoryName(source), $".{Guid.NewGuid():N}.dps-delete");

			try
			{
				// Move first, then verify the actual object being deleted rather than a path
				// that the running game could have replaced in the meantime.
				MoveWithoutOverwrite(source, quarantine);
			}
			catch (FileNotFoundException)
			{
				error = null;
				return true;
			}
			catch (DirectoryNotFoundException)
			{
				error = null;
				return true;
			}
			catch (Exception exception)
			{
				error = exception.Message;
				return false;
			}

			try
			{
				onQuarantined?.Invoke(quarantine);
				using var stream = new FileStream(quarantine, FileMode.Open, FileAccess.Read,
					FileShare.Read | FileShare.Delete);
				if (ValidateCurrent(record, ReadFile(stream), record.RawContent, out error))
				{
					File.Delete(quarantine);
					error = null;
					return true;
				}
			}
			catch (Exception exception)
			{
				error = exception.Message;
			}

			RestoreWithoutOverwrite(quarantine, source, ref error);
			return false;
		}

		internal static bool TryWriteFile(SaveRecord record, string content, bool allowRecreate, string expectedCurrent,
			out string error, Action<string> onStaged = null, Action<string> onQuarantined = null)
		{
			string source = Path.GetFullPath(record.WritePath);
			string directory = Path.GetDirectoryName(source);
			string staged = Path.Combine(directory, $".{Guid.NewGuid():N}.dps-write");
			string quarantine = Path.Combine(directory, $".{Guid.NewGuid():N}.dps-recovery");
			bool movedOriginal = false;
			bool ownsStaged = false;
			bool published = false;
			error = null;

			try
			{
				if (allowRecreate)
				{
					Directory.CreateDirectory(directory);
				}

				// Complete the entire write before touching the original. Flush failures cannot damage it.
				byte[] bytes = _strictUtf8.GetBytes(content);
				using (var stream = new FileStream(staged, FileMode.CreateNew, FileAccess.Write, FileShare.None))
				{
					ownsStaged = true;
					stream.Write(bytes, 0, bytes.Length);
					stream.Flush(true);
				}

				onStaged?.Invoke(staged);
				// Retain the read handle through publication to exclude cooperating writers.
				using var original = allowRecreate ? null :
					new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
				if (original != null)
				{
					if (!ValidateCurrent(record, ReadFile(original), expectedCurrent, out error))
					{
						return false;
					}

					// Move the actual file that would be overwritten, not a previously checked path.
					MoveWithoutOverwrite(source, quarantine);
					movedOriginal = true;
					onQuarantined?.Invoke(quarantine);
				}

				using var verified = movedOriginal ?
					new FileStream(quarantine, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete) : null;
				if (verified != null && !ValidateCurrent(record, ReadFile(verified), expectedCurrent, out error))
				{
					return false;
				}

				// A concurrent recreation must never be replaced, even if an overwrite was confirmed.
				MoveWithoutOverwrite(staged, source);
				published = true;
				if (movedOriginal)
				{
					DeleteTemporary(quarantine);
				}

				return true;
			}
			catch (Exception exception)
			{
				error = exception.Message;
				return false;
			}
			finally
			{
				if (movedOriginal && !published)
				{
					RestoreWithoutOverwrite(quarantine, source, ref error);
				}

				if (ownsStaged && !published)
				{
					DeleteTemporary(staged);
				}
			}
		}

		private static void RestoreWithoutOverwrite(string quarantine, string source, ref string error)
		{
			try
			{
				MoveWithoutOverwrite(quarantine, source);
			}
			catch (Exception)
			{
				error += $" Could not restore without overwriting the current save. Check the preserved file at: {quarantine}";
			}
		}

		private static void DeleteTemporary(string path)
		{
			try
			{
				File.Delete(path);
			}
			catch (Exception exception)
			{
				Debug.LogWarning($"{LogPrefix} Could not clean temporary file {path}: {exception.Message}");
			}
		}

		// Mono's File.Move implementation on Unix is not a compare-and-swap operation.
		// Require the filesystem's atomic no-replace rename; fail safely if unsupported.
		private static void MoveWithoutOverwrite(string source, string destination)
		{
			if (Application.platform == RuntimePlatform.WindowsEditor)
			{
				File.Move(source, destination);
				return;
			}

			const int atCurrentDirectory = -100;
			const uint renameExclusiveMac = 0x00000004;
			const uint renameNoReplaceLinux = 1;
			int result = Application.platform == RuntimePlatform.OSXEditor
				? RenameMac(source, destination, renameExclusiveMac)
				: RenameLinux(atCurrentDirectory, source, atCurrentDirectory, destination, renameNoReplaceLinux);
			if (result == 0)
			{
				return;
			}

			int code = Marshal.GetLastWin32Error();
			const int noSuchFile = 2;
			if (code == noSuchFile)
			{
				throw new FileNotFoundException("The save no longer exists. Refresh the inspector.", source);
			}

			throw new IOException($"Could not safely move the save without replacing an existing file: {new Win32Exception(code).Message}");
		}

		[DllImport("libc", EntryPoint = "renamex_np", SetLastError = true)]
		private static extern int RenameMac(string source, string destination, uint flags);

		[DllImport("libc", EntryPoint = "renameat2", SetLastError = true)]
		private static extern int RenameLinux(int sourceDirectory, string source, int destinationDirectory,
			string destination, uint flags);

		private static string ReadFile(FileStream stream)
		{
			if (stream.Length > FileSaveScanner.MaxContentBytes)
			{
				throw new IOException("The current save is too large to verify safely. Refresh the inspector.");
			}

			// The runtime file provider writes text. Reject malformed UTF-8 without replacement.
			using var reader = new StreamReader(stream, _strictUtf8, false, 4096, true);
			return reader.ReadToEnd();
		}

		private static bool ValidateCurrent(SaveRecord record, string raw, string expectedCurrent, out string error)
		{
			var context = new SaveInspectorContext(record.Source, record.Key, record.Location, raw);
			if (!SaveInspectorProviders.TryResolve(context, out SaveInspectorProvider provider, out _) ||
				provider.GetType() != record.Provider.GetType() ||
				!SaveEnvelopeParser.TryParse(provider, context, out _, out _))
			{
				error = "The stored save no longer matches the selected provider. Refresh the inspector before editing.";
				return false;
			}

			if (!string.Equals(raw, expectedCurrent, StringComparison.Ordinal))
			{
				error = "The save changed since it was loaded or confirmed. Refresh the inspector before proceeding.";
				return false;
			}

			error = null;
			return true;
		}

		public static void Reveal(SaveRecord record)
		{
			if (record == null)
			{
				EditorUtility.RevealInFinder(FileSaveScanner.RootPath);
				return;
			}

			if (record.Source == SaveSource.File)
			{
				EditorUtility.RevealInFinder(record.WritePath);
				return;
			}

			EditorGUIUtility.systemCopyBuffer = record.Location;
			Debug.Log($"{LogPrefix} PlayerPrefs location copied to clipboard: {record.Location}");
		}
	}
}