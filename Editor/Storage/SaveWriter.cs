using System;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace DTech.DataPersistence.Editor
{
	internal static class SaveWriter
	{
		private const string LogPrefix = "[DataPersistence]";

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

			if (record.Source == SaveSource.File)
			{
				try
				{
					if (!File.Exists(record.WritePath))
					{
						return true;
					}

					return File.GetLastWriteTimeUtc(record.WritePath).Ticks != record.DiskTicksUtcSnapshot;
				}
				catch (Exception)
				{
					return false;
				}
			}

			string current = PlayerPrefs.GetString(record.Key, null);
			return !string.Equals(current, record.RawContent, StringComparison.Ordinal);
		}

		public static bool TryWrite(SaveRecord record, string content, out string error)
		{
			if (record == null)
			{
				error = "No save selected.";
				return false;
			}

			try
			{
				if (record.Source == SaveSource.File)
				{
					string directory = Path.GetDirectoryName(record.WritePath);
					if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
					{
						Directory.CreateDirectory(directory);
					}
					
					File.WriteAllText(record.WritePath, content);
					record.DiskTicksUtcSnapshot = File.GetLastWriteTimeUtc(record.WritePath).Ticks;
					record.DiskTimestamp = File.GetLastWriteTime(record.WritePath);
				}
				else
				{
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

			if (SaveEnvelopeParser.TryParse(content, out SaveEntity entity, out string parseError))
			{
				record.ApplyEnvelope(entity);
			}
			else
			{
				record.HasEnvelope = false;
				record.IsCrypted = false;
				record.LastWriteTime = 0L;
				record.ParseError = parseError;
			}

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

			try
			{
				if (record.Source == SaveSource.File)
				{
					if (File.Exists(record.WritePath))
					{
						File.Delete(record.WritePath);
					}
				}
				else
				{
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