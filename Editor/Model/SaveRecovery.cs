using System;
using System.IO;
using UnityEngine;

namespace DTech.DataPersistence.Editor
{
	internal enum SaveRecoveryKind
	{
		Interrupted,
		EditedBackup,
		DeletedBackup,
	}

	internal sealed class SaveRecovery
	{
		private const string DirectoryPrefix = ".dps-recovery-";
		private const string EditedPrefix = ".dps-backup-";
		private const string DeletedPrefix = ".dps-deleted-";
		public string Root { get; }
		public string OriginalPath { get; }
		public string RecoveryPath { get; private set; }
		public SaveRecoveryKind Kind { get; private set; }
		public bool OriginalExists => File.Exists(OriginalPath) || Directory.Exists(OriginalPath);

		private SaveRecovery(string root, string originalPath, string recoveryPath, SaveRecoveryKind kind = SaveRecoveryKind.Interrupted)
		{
			Root = root;
			OriginalPath = originalPath;
			RecoveryPath = recoveryPath;
			Kind = kind;
		}

		public static SaveRecovery Create(string root, string originalPath)
		{
			originalPath = Path.GetFullPath(originalPath);
			string directory = Path.Combine(Path.GetDirectoryName(originalPath),
				DirectoryPrefix + Guid.NewGuid().ToString("N"));
			Directory.CreateDirectory(directory);
			var recovery = new SaveRecovery(root, originalPath, Path.Combine(directory, Path.GetFileName(originalPath)));
			try
			{
				SaveFileSafety.RestrictRecoveryDirectory(directory);
				return recovery;
			}
			catch (Exception)
			{
				recovery.CleanEmptyDirectory();
				throw;
			}
		}

		internal static bool IsRecoveryDirectory(string directory)
		{
			return TryReadKind(directory, out _, out _);
		}

		private static bool TryReadKind(string directory, out SaveRecoveryKind kind, out string identifier)
		{
			string name = Path.GetFileName(directory);
			foreach (SaveRecoveryKind candidate in new[] { SaveRecoveryKind.Interrupted, SaveRecoveryKind.EditedBackup,
				SaveRecoveryKind.DeletedBackup })
			{
				string prefix = Prefix(candidate);
				if (name.StartsWith(prefix, StringComparison.Ordinal) &&
					Guid.TryParseExact(name.Substring(prefix.Length), "N", out _))
				{
					kind = candidate;
					identifier = name.Substring(prefix.Length);
					return true;
				}
			}

			kind = SaveRecoveryKind.Interrupted;
			identifier = null;
			return false;
		}

		private static string Prefix(SaveRecoveryKind kind)
		{
			switch (kind)
			{
				case SaveRecoveryKind.EditedBackup: return EditedPrefix;
				case SaveRecoveryKind.DeletedBackup: return DeletedPrefix;
				default: return DirectoryPrefix;
			}
		}

		internal static SaveRecovery FromPath(string root, string recoveryPath)
		{
			string directory = Path.GetDirectoryName(recoveryPath);
			if (!TryReadKind(directory, out SaveRecoveryKind kind, out _))
			{
				throw new IOException("Invalid recovery directory.");
			}

			string originalPath = Path.Combine(Path.GetDirectoryName(directory), Path.GetFileName(recoveryPath));
			return new SaveRecovery(root, originalPath, recoveryPath, kind);
		}

		internal void MarkCompleted(SaveRecoveryKind kind)
		{
			// Renaming the private directory records completion without rewriting its contents.
			// If the rename fails (e.g. another handle still holds the file on Windows),
			// the preserved file remains discoverable as an interrupted operation.
			try
			{
				string directory = Path.GetDirectoryName(RecoveryPath);
				if (!TryReadKind(directory, out _, out string identifier))
				{
					throw new IOException("Invalid recovery directory.");
				}

				string destination = Path.Combine(Path.GetDirectoryName(directory), Prefix(kind) + identifier);
				SaveFileSafety.EnsurePath(Root, RecoveryPath, false, false);
				SaveFileSafety.MoveWithoutOverwrite(directory, destination);
				RecoveryPath = Path.Combine(destination, Path.GetFileName(RecoveryPath));
				Kind = kind;
			}
			catch (Exception exception)
			{
				Debug.LogWarning($"[DataPersistence] Preserved file at {RecoveryPath}; unable to mark backup: {exception.Message}");
			}
		}

		public bool TryGetInfo(out long size, out DateTime modifiedUtc)
		{
			size = 0;
			modifiedUtc = default;
			try
			{
				SaveFileSafety.EnsurePath(Root, RecoveryPath, false, false);
				var info = new FileInfo(RecoveryPath);
				size = info.Length;
				modifiedUtc = info.LastWriteTimeUtc;
				return true;
			}
			catch (Exception)
			{
				return false;
			}
		}

		public bool TryRemoveBackup(long expectedSize, DateTime expectedModifiedUtc, out string error)
		{
			if (Kind == SaveRecoveryKind.Interrupted)
			{
				error = "Inspect or restore interrupted saves before removing them manually.";
				return false;
			}

			try
			{
				SaveFileSafety.EnsurePath(Root, RecoveryPath, false, true);
				if (!TryGetInfo(out long size, out DateTime modifiedUtc) ||
					size != expectedSize || modifiedUtc != expectedModifiedUtc)
				{
					error = "The backup changed. Refresh and review it before removing it.";
					return false;
				}

				// Only an explicit user action may permanently remove a preserved file.
				// Never modify the original destination during backup cleanup.
				File.Delete(RecoveryPath);
				CleanEmptyDirectory();
				error = null;
				return true;
			}
			catch (Exception exception)
			{
				error = exception.Message;
				return false;
			}
		}

		public bool TryRestore(out string error)
		{
			try
			{
				SaveFileSafety.EnsurePath(Root, RecoveryPath, false, false);
				SaveFileSafety.EnsurePath(Root, OriginalPath, true, false);
				// Check and move without overwrite, including a concurrent recreation after confirmation.
				if (OriginalExists)
				{
					error = "The original path is occupied. Both files have been kept; reveal them to compare manually.";
					return false;
				}

				SaveFileSafety.MoveWithoutOverwrite(RecoveryPath, OriginalPath);
				CleanEmptyDirectory();
				error = null;
				return true;
			}
			catch (Exception exception)
			{
				error = exception.Message;
				return false;
			}
		}

		internal void CleanEmptyDirectory()
		{
			try
			{
				string directory = Path.GetDirectoryName(RecoveryPath);
				if (Directory.Exists(directory) && Directory.GetFileSystemEntries(directory).Length == 0)
				{
					Directory.Delete(directory);
				}
			}
			catch (Exception exception)
			{
				Debug.LogWarning($"[DataPersistence] Could not clean recovery directory: {exception.Message}");
			}
		}
	}
}
