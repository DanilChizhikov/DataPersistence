using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Microsoft.Win32;
using UnityEngine;

namespace DTech.DataPersistence.Editor
{
	internal static class WindowsPlayerPrefsReader
	{
		private const string HashMarker = "_h";
		private static readonly UTF8Encoding _strictUtf8 = new UTF8Encoding(false, true);

		public static string GetLocation(string company, string product)
		{
			return $"HKCU\\{GetSubKey(company, product)}";
		}

		public static bool TryRead(string company, string product, Dictionary<string, string> values,
			HashSet<string> unverifiedKeys, out string error)
		{
			try
			{
				// PlayerPrefs mutates the editor hive, never the standalone player's hive.
				using RegistryKey root = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Default);
				using RegistryKey key = root.OpenSubKey(GetSubKey(company, product), false);
				if (key != null)
				{
					foreach (string name in key.GetValueNames())
					{
						if (key.GetValue(name) is byte[] bytes)
						{
							AddValue(name, bytes, values, unverifiedKeys, ReadEditorValue);
						}
					}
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

		internal static void AddValue(string name, byte[] bytes, Dictionary<string, string> values,
			HashSet<string> unverifiedKeys, Func<string, string> readEditorValue)
		{
			if (string.IsNullOrEmpty(name) || bytes == null || bytes.Length == 0)
			{
				return;
			}

			string value;
			try
			{
				int length = bytes.Length;
				if (bytes[length - 1] == 0)
				{
					length--;
				}
				value = _strictUtf8.GetString(bytes, 0, length);
			}
			catch (DecoderFallbackException)
			{
				return;
			}

			int marker = name.LastIndexOf(HashMarker, StringComparison.Ordinal);
			bool hashed = marker > 0 && uint.TryParse(name.Substring(marker + HashMarker.Length),
				NumberStyles.None, CultureInfo.InvariantCulture, out _);
			string candidate = hashed ? name.Substring(0, marker) : name;

			// The registry suffix is an implementation detail. Confirm the actual editor value,
			// and never grant edit access when multiple registry names map to one logical key.
			if (values.ContainsKey(candidate) || !string.Equals(readEditorValue(candidate), value, StringComparison.Ordinal))
			{
				unverifiedKeys.Add(candidate);
			}

			values[candidate] = value;
		}

		private static string GetSubKey(string company, string product)
		{
			return $"Software\\Unity\\UnityEditor\\{company}\\{product}";
		}

		private static string ReadEditorValue(string key)
		{
			return PlayerPrefs.HasKey(key) ? PlayerPrefs.GetString(key, null) : null;
		}
	}
}
