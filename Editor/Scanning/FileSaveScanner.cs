using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace DTech.DataPersistence.Editor
{
	internal static class FileSaveScanner
	{
		internal const long MaxContentBytes = 1048576L;
		private const int BinaryProbeBytes = 512;

		private static readonly string[] _noiseDirectories =
		{
			"Unity",
			"il2cpp_cache",
			"analytics",
			"Analytics",
			"AssetBundles",
			"Logs",
			"Crashes",
			"cache",
		};

		public static string RootPath => Application.persistentDataPath;

		public static void Scan(SaveScanResult result, IReadOnlyList<string> extensions, bool allExtensions)
		{
			ScanRoot(RootPath, result, extensions, allExtensions);
		}

		internal static void ScanRoot(string root, SaveScanResult result, IReadOnlyList<string> extensions, bool allExtensions)
		{
			if (!Directory.Exists(root))
			{
				result.AddNotice($"persistentDataPath does not exist yet: {root}");
				return;
			}

			var pending = new Stack<string>();
			pending.Push(root);
			while (pending.Count > 0)
			{
				string directory = pending.Pop();
				try
				{
					// Do not enumerate directory links, including links back into already scanned paths.
					if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0)
					{
						result.AddNotice($"Skipped symbolic link or junction: {directory}");
						continue;
					}

					if (directory != root && SaveRecovery.IsRecoveryDirectory(directory))
					{
						ScanRecoveryDirectory(root, directory, result);
						continue;
					}

					foreach (string path in Directory.EnumerateFiles(directory))
					{
						if (IsRecoveryArtifact(path))
						{
							if (!path.EndsWith(".dps-write", StringComparison.Ordinal))
							{
								result.AddNotice($"Unassociated legacy recovery file (manual inspection required): {path}");
							}
							continue;
						}

						if (IsInNoiseDirectory(root, path) ||
							(!allExtensions && !MatchesExtension(path, extensions)))
						{
							continue;
						}

						SaveRecord record = BuildRecord(root, path);
						if (record != null)
						{
							result.Records.Add(record);
						}
					}

					foreach (string child in Directory.EnumerateDirectories(directory))
					{
						pending.Push(child);
					}
				}
				catch (Exception exception)
				{
					result.AddNotice($"Failed to enumerate {directory}: {exception.Message}");
				}
			}
		}

		private static void ScanRecoveryDirectory(string root, string directory, SaveScanResult result)
		{
			// The recovery directory's parent and each original filename together identify
			// the exact destination, even when neither the editor nor the game was shut down cleanly.
			foreach (string path in Directory.EnumerateFiles(directory))
			{
				if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
				{
					result.AddNotice($"Recovery contains an unsafe symbolic link: {path}");
					continue;
				}

				result.Recoveries.Add(SaveRecovery.FromPath(root, path));
			}
		}

		private static bool IsRecoveryArtifact(string path)
		{
			string name = Path.GetFileName(path);
			int separator = name.IndexOf('.', 1);
			if (!name.StartsWith(".", StringComparison.Ordinal) || separator != 33 ||
				!Guid.TryParseExact(name.Substring(1, 32), "N", out _))
			{
				return false;
			}

			string extension = name.Substring(separator);
			return extension == ".dps-write" || extension == ".dps-recovery" || extension == ".dps-delete";
		}

		private static bool IsInNoiseDirectory(string root, string path)
		{
			string relative = GetRelativePath(root, path);
			string[] segments = relative.Split('/');
			
			for (int i = 0; i < segments.Length - 1; i++)
			{
				for (int j = 0; j < _noiseDirectories.Length; j++)
				{
					if (string.Equals(segments[i], _noiseDirectories[j], StringComparison.OrdinalIgnoreCase))
					{
						return true;
					}
				}
			}

			return false;
		}

		private static bool MatchesExtension(string path, IReadOnlyList<string> extensions)
		{
			if (extensions == null || extensions.Count == 0)
			{
				return false;
			}

			string extension = Path.GetExtension(path);
			if (string.IsNullOrEmpty(extension))
			{
				return false;
			}

			extension = extension.TrimStart('.');
			for (int i = 0; i < extensions.Count; i++)
			{
				if (string.Equals(extension, extensions[i], StringComparison.OrdinalIgnoreCase))
				{
					return true;
				}
			}

			return false;
		}

		private static SaveRecord BuildRecord(string root, string path)
		{
			FileInfo info;
			FileAttributes attributes;

			try
			{
				attributes = File.GetAttributes(path);
				info = new FileInfo(path);
				if ((attributes & FileAttributes.ReparsePoint) == 0 && !info.Exists)
				{
					return null;
				}
			}
			catch (Exception)
			{
				return null;
			}

			var record = new SaveRecord
			{
				Source = SaveSource.File,
				Key = BuildKey(root, path),
				Location = path,
				WritePath = path,
				ScanRoot = root,
				RawContent = string.Empty,
				ContentLoaded = false,
			};

			if ((attributes & FileAttributes.ReparsePoint) != 0)
			{
				record.MutationError = "Symbolic links and junctions cannot be inspected or edited.";
				record.ParseError = record.MutationError;
				return record;
			}

			record.SizeBytes = info.Length;
			record.DiskTimestamp = info.LastWriteTime;
			record.DiskTicksUtcSnapshot = info.LastWriteTimeUtc.Ticks;
			if ((attributes & FileAttributes.ReadOnly) != 0)
			{
				record.MutationError = "This save file is read-only.";
			}

			if (info.Length > MaxContentBytes)
			{
				record.ParseError = $"Too large to edit ({info.Length} bytes).";
				return record;
			}

			if (IsBinary(path))
			{
				record.ParseError = "Binary content.";
				return record;
			}

			try
			{
				record.RawContent = File.ReadAllText(path, new UTF8Encoding(false, true));
				record.ContentLoaded = true;
				record.SizeBytes = Encoding.UTF8.GetByteCount(record.RawContent);
			}
			catch (Exception exception)
			{
				record.ParseError = $"Failed to read: {exception.Message}";
				return record;
			}

			SaveEnvelopeParser.Apply(record);

			return record;
		}

		private static bool IsBinary(string path)
		{
			try
			{
				using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
				byte[] buffer = new byte[BinaryProbeBytes];
				int read = stream.Read(buffer, 0, buffer.Length);
				for (int i = 0; i < read; i++)
				{
					if (buffer[i] == 0)
					{
						return true;
					}
				}
			}
			catch (Exception)
			{
				return true;
			}

			return false;
		}

		private static string BuildKey(string root, string path)
		{
			string relative = GetRelativePath(root, path);
			string extension = Path.GetExtension(relative);
			if (!string.IsNullOrEmpty(extension))
			{
				relative = relative.Substring(0, relative.Length - extension.Length);
			}

			return relative;
		}

		private static string GetRelativePath(string root, string path)
		{
			string relative = path;
			if (path.StartsWith(root, StringComparison.Ordinal))
			{
				relative = path.Substring(root.Length);
			}

			relative = relative.Replace(Path.DirectorySeparatorChar, '/');
			relative = relative.Replace(Path.AltDirectorySeparatorChar, '/');
			return relative.TrimStart('/');
		}
	}
}