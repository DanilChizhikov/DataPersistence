using System;
using System.IO;
using UnityEngine;

namespace DTech.DataPersistence.Editor
{
	internal sealed class SaveRecovery
	{
		private const string DirectoryPrefix = ".dps-recovery-";
		public string Root { get; }
		public string OriginalPath { get; }
		public string RecoveryPath { get; }
		public bool OriginalExists => File.Exists(OriginalPath) || Directory.Exists(OriginalPath);

		private SaveRecovery(string root, string originalPath, string recoveryPath)
		{
			Root = root;
			OriginalPath = originalPath;
			RecoveryPath = recoveryPath;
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
			string name = Path.GetFileName(directory);
			return name.StartsWith(DirectoryPrefix, StringComparison.Ordinal) &&
				Guid.TryParseExact(name.Substring(DirectoryPrefix.Length), "N", out _);
		}

		internal static SaveRecovery FromPath(string root, string recoveryPath)
		{
			string directory = Path.GetDirectoryName(recoveryPath);
			if (!IsRecoveryDirectory(directory))
			{
				throw new IOException("Invalid recovery directory.");
			}

			string originalPath = Path.Combine(Path.GetDirectoryName(directory), Path.GetFileName(recoveryPath));
			return new SaveRecovery(root, originalPath, recoveryPath);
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
