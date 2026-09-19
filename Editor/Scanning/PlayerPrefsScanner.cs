using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace DTech.DataPersistence.Editor
{
	internal static class PlayerPrefsScanner
	{
		private static readonly string[] _systemPrefixes =
		{
			"unity.",
			"unity_",
			"Unity",
			"Screenmanager",
		};

		public static void Scan(SaveScanResult result, bool includeSystemKeys)
		{
			string company = Application.companyName;
			string product = Application.productName;

			var values = new Dictionary<string, string>();
			var unverifiedKeys = new HashSet<string>();
			string location;
			string error;

			switch (Application.platform)
			{
				case RuntimePlatform.OSXEditor:
					location = MacPlayerPrefsReader.GetLocation(company, product);
					MacPlayerPrefsReader.TryRead(company, product, values, out error);
					break;

				case RuntimePlatform.WindowsEditor:
					location = WindowsPlayerPrefsReader.GetLocation(company, product);
					WindowsPlayerPrefsReader.TryRead(company, product, values, unverifiedKeys, out error);
					break;

				default:
					result.AddNotice("PlayerPrefs enumeration is not supported on this editor platform. File saves are still listed.");
					return;
			}

			if (!string.IsNullOrEmpty(error))
			{
				result.AddNotice($"PlayerPrefs scan failed: {error}");
				return;
			}

			foreach (KeyValuePair<string, string> pair in values)
			{
				bool isSystemKey = IsSystemKey(pair.Key);
				if (isSystemKey && !includeSystemKeys)
				{
					continue;
				}

				result.Records.Add(BuildRecord(pair.Key, pair.Value, location, isSystemKey,
					!unverifiedKeys.Contains(pair.Key)));
			}
		}

		private static bool IsSystemKey(string key)
		{
			if (string.IsNullOrEmpty(key))
			{
				return false;
			}

			for (int i = 0; i < _systemPrefixes.Length; i++)
			{
				if (key.StartsWith(_systemPrefixes[i], StringComparison.Ordinal))
				{
					return true;
				}
			}

			return false;
		}

		private static SaveRecord BuildRecord(string key, string value, string location, bool isSystemKey,
			bool keyVerified)
		{
			var record = new SaveRecord
			{
				Source = SaveSource.PlayerPrefs,
				Key = key,
				Location = location,
				WritePath = null,
				RawContent = value ?? string.Empty,
				ContentLoaded = true,
				SizeBytes = Encoding.UTF8.GetByteCount(value ?? string.Empty),
				DiskTimestamp = DateTime.MinValue,
				IsSystemKey = isSystemKey,
				KeyVerified = keyVerified,
			};

			if (SaveEnvelopeParser.TryParse(record.RawContent, out SaveEntity entity, out string parseError))
			{
				record.ApplyEnvelope(entity);
			}
			else
			{
				record.ParseError = parseError;
			}

			return record;
		}
	}
}