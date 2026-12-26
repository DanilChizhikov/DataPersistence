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

		// Read the exact version that the user will be asked to overwrite.
		public static bool TryReadCurrent(SaveRecord record, out string raw, out string error)
		{
			raw = null;
			error = null;
			try
			{
				if (record.Source == SaveSource.File)
				{
					SaveFileSafety.EnsurePath(GetRoot(record), record.WritePath, true, false);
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
			string root = GetRoot(record);
			SaveRecovery recovery = null;
			bool moved = false;
			bool deleted = false;
			error = null;
			try
			{
				SaveFileSafety.EnsurePath(root, source, true, true);
				if (!Directory.Exists(Path.GetDirectoryName(source)))
				{
					return true;
				}

				// The durable recovery path identifies the original even if the process stops here.
				recovery = SaveRecovery.Create(root, source);
				SaveFileSafety.MoveWithoutOverwrite(source, recovery.RecoveryPath);
				moved = true;
				onQuarantined?.Invoke(recovery.RecoveryPath);
				SaveFileSafety.EnsurePath(root, recovery.RecoveryPath, false, true);
				using var stream = new FileStream(recovery.RecoveryPath, FileMode.Open, FileAccess.Read,
					FileShare.Read | FileShare.Delete);
				if (!ValidateCurrent(record, ReadFile(stream), record.RawContent, out error))
				{
					return false;
				}

				// Even a moved file may still have a live writer on Unix. Retain it rather
				// than unlinking an unconditionally confirmed snapshot.
				deleted = true;
				return true;
			}
			catch (FileNotFoundException) when (!moved)
			{
				return true;
			}
			catch (DirectoryNotFoundException) when (!moved)
			{
				return true;
			}
			catch (Exception exception)
			{
				error = exception.Message;
				return false;
			}
			finally
			{
				if (moved)
				{
					if (deleted)
					{
						recovery.MarkCompleted(SaveRecoveryKind.DeletedBackup);
					}
					else
					{
						RestoreWithoutOverwrite(recovery, ref error);
					}
				}

				recovery?.CleanEmptyDirectory();
			}
		}

		internal static bool TryWriteFile(SaveRecord record, string content, bool allowRecreate, string expectedCurrent,
			out string error, Action<string> onStaged = null, Action<string> onQuarantined = null,
			Action<string> onVerified = null)
		{
			string root = GetRoot(record);
			string source = Path.GetFullPath(record.WritePath);
			string directory = Path.GetDirectoryName(source);
			string staged = Path.Combine(directory, $".{Guid.NewGuid():N}.dps-write");
			SaveRecovery recovery = null;
			bool movedOriginal = false;
			bool ownsStaged = false;
			bool published = false;
			error = null;

			try
			{
				SaveFileSafety.EnsurePath(root, source, allowRecreate, true);
				if (allowRecreate)
				{
					Directory.CreateDirectory(directory);
					SaveFileSafety.EnsurePath(root, source, true, true);
				}

				// Preserve the old write-access precondition. A protected file must not
				// become editable merely because the directory permits renaming.
				if (!allowRecreate)
				{
					using var original = new FileStream(source, FileMode.Open, FileAccess.ReadWrite,
						FileShare.Read | FileShare.Delete);
					if (!ValidateCurrent(record, ReadFile(original), expectedCurrent, out error))
					{
						return false;
					}
				}

				// Create an empty file, restrict access, then complete and flush the write before moving the original.
				byte[] bytes = _strictUtf8.GetBytes(content);
				using (var stream = new FileStream(staged, FileMode.CreateNew, FileAccess.Write, FileShare.None))
				{
					ownsStaged = true;
				}

				SaveFileSafety.RestrictStagedFile(staged, allowRecreate ? null : source);
				using (var stream = new FileStream(staged, FileMode.Open, FileAccess.Write, FileShare.None))
				{
					stream.Write(bytes, 0, bytes.Length);
					stream.Flush(true);
				}

				DateTime writtenAt = File.GetLastWriteTimeUtc(staged);
				onStaged?.Invoke(staged);
				SaveFileSafety.EnsurePath(root, source, allowRecreate, true);
				if (!allowRecreate)
				{
					// Move the actual file that would be overwritten, not a checked path.
					// The original name is kept inside a unique sibling recovery directory.
					recovery = SaveRecovery.Create(root, source);
					SaveFileSafety.MoveWithoutOverwrite(source, recovery.RecoveryPath);
					movedOriginal = true;
					onQuarantined?.Invoke(recovery.RecoveryPath);
					SaveFileSafety.EnsurePath(root, recovery.RecoveryPath, false, true);
				}

				// Only the quarantined object is authoritative. Request write exclusion,
				// but do not rely on FileShare being enforced by every runtime/filesystem.
				using var verified = movedOriginal ?
					new FileStream(recovery.RecoveryPath, FileMode.Open, FileAccess.ReadWrite,
						FileShare.Read | FileShare.Delete) : null;
				if (verified != null)
				{
					if (!ValidateCurrent(record, ReadFile(verified), expectedCurrent, out error))
					{
						return false;
					}

					onVerified?.Invoke(recovery.RecoveryPath);
					SaveFileSafety.PreserveMetadata(staged, recovery.RecoveryPath);
					// Metadata copying must not make an edited file look unchanged to backup tools.
					File.SetLastWriteTimeUtc(staged, writtenAt);
					SaveFileSafety.EnsurePath(root, staged, false, true);
					using var prepared = new FileStream(staged, FileMode.Open, FileAccess.Read, FileShare.Read);
					using var preparedText = new StreamReader(prepared, _strictUtf8, false);
					if (!string.Equals(preparedText.ReadToEnd(), content, StringComparison.Ordinal))
					{
						error = "Prepared save changed during metadata preservation. The original will be restored.";
						return false;
					}
				}

				SaveFileSafety.EnsurePath(root, source, true, true);
				if (verified != null)
				{
					verified.Position = 0;
					if (!ValidateCurrent(record, ReadFile(verified), expectedCurrent, out error))
					{
						return false;
					}
				}

				// A concurrent recreation must never be replaced, even if an overwrite was confirmed.
				SaveFileSafety.MoveWithoutOverwrite(staged, source);
				published = true;
				// Keep the old file even if an existing writer changes its contents later.
				return true;
			}
			catch (Exception exception)
			{
				error = exception.Message;
				return false;
			}
			finally
			{
				if (movedOriginal)
				{
					if (published)
					{
						recovery.MarkCompleted(SaveRecoveryKind.EditedBackup);
					}
					else
					{
						RestoreWithoutOverwrite(recovery, ref error);
					}
				}

				recovery?.CleanEmptyDirectory();
				if (ownsStaged && !published)
				{
					DeleteTemporary(staged);
				}
			}
		}

		private static string GetRoot(SaveRecord record)
		{
			return record.ScanRoot ?? Path.GetDirectoryName(Path.GetFullPath(record.WritePath));
		}

		private static void RestoreWithoutOverwrite(SaveRecovery recovery, ref string error)
		{
			if (!recovery.TryRestore(out string restoreError))
			{
				error += $" Could not restore without overwriting the current save. {restoreError} " +
					$"Check the Recovery menu or the preserved file at: {recovery.RecoveryPath}";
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