using System;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace DTech.DataPersistence.Editor
{
	internal static class SaveWriter
	{
		private const string LogPrefix = "[DataPersistence]";
		private static readonly UTF8Encoding _strictUtf8 = new UTF8Encoding(true, true);

		public static bool Exists(SaveRecord record)
		{
			if (record == null)
			{
				return false;
			}

			return record.Source == SaveSource.File
				? File.Exists(record.WritePath)
				: PlayerPrefs.HasKey(record.Key);
		}

		public static bool HasChangedOnDisk(SaveRecord record)
		{
			if (record == null)
			{
				return false;
			}

			try
			{
				if (record.Source == SaveSource.File)
				{
					using var stream = new FileStream(record.WritePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
					return !string.Equals(ReadFile(stream), record.RawContent, StringComparison.Ordinal);
				}

				return !PlayerPrefs.HasKey(record.Key) ||
					!string.Equals(PlayerPrefs.GetString(record.Key, null), record.RawContent, StringComparison.Ordinal);
			}
			catch (Exception)
			{
				return true;
			}
		}

		public static bool TryWrite(SaveRecord record, string content, out string error, bool allowRecreate = false, bool allowOverwrite = false)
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
					if (!TryWriteFile(record, content, allowRecreate, allowOverwrite, out error))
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
						if (!ValidateCurrent(record, PlayerPrefs.GetString(record.Key, null), out error, allowOverwrite))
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
					if (!ValidateCurrent(record, PlayerPrefs.GetString(record.Key, null), out error))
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
				File.Move(source, quarantine);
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
				bool canDelete;
				using (var stream = new FileStream(quarantine, FileMode.Open, FileAccess.Read, FileShare.Read))
				{
					canDelete = ValidateCurrent(record, ReadFile(stream), out error);
				}

				if (canDelete)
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

			// Never overwrite a newly created save when restoring the original.
			try
			{
				File.Move(quarantine, source);
			}
			catch (Exception)
			{
				error += $" Could not restore without overwriting the current save. Check the preserved file at: {quarantine}";
			}

			return false;
		}

		private static bool TryWriteFile(SaveRecord record, string content, bool allowRecreate, bool allowOverwrite, out string error)
		{
			byte[] bytes = _strictUtf8.GetBytes(content);
			FileStream stream = null;
			bool existing = false;
			try
			{
				try
				{
					stream = new FileStream(record.WritePath, FileMode.Open, FileAccess.ReadWrite, FileShare.Read);
					existing = true;
				}
				catch (FileNotFoundException)
				{
					// Recreate only after the explicit UI confirmation.
				}
				catch (DirectoryNotFoundException)
				{
				}

				if (existing)
				{
					if (!ValidateCurrent(record, ReadFile(stream), out error, allowOverwrite))
					{
						return false;
					}
				}
				else
				{
					if (!allowRecreate)
					{
						error = "The save no longer exists. Confirm recreation before writing.";
						return false;
					}

					string directory = Path.GetDirectoryName(record.WritePath);
					if (!string.IsNullOrEmpty(directory))
					{
						Directory.CreateDirectory(directory);
					}

					// CreateNew refuses to overwrite a save created since the confirmation.
					stream = new FileStream(record.WritePath, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
				}

				// Check the current format and write through the same open file handle.
				stream.Position = 0;
				stream.Write(bytes, 0, bytes.Length);
				stream.SetLength(bytes.Length);
				error = null;
				return true;
			}
			finally
			{
				stream?.Dispose();
			}
		}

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

		private static bool ValidateCurrent(SaveRecord record, string raw, out string error, bool allowOverwrite = true)
		{
			var context = new SaveInspectorContext(record.Source, record.Key, record.Location, raw);
			if (!SaveInspectorProviders.TryResolve(context, out SaveInspectorProvider provider, out _) ||
				provider.GetType() != record.Provider.GetType() ||
				!SaveEnvelopeParser.TryParse(provider, context, out _, out _))
			{
				error = "The stored save no longer matches the selected provider. Refresh the inspector before editing.";
				return false;
			}

			if (!allowOverwrite && !string.Equals(raw, record.RawContent, StringComparison.Ordinal))
			{
				error = "The save changed since it was loaded. Confirm overwrite before writing.";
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