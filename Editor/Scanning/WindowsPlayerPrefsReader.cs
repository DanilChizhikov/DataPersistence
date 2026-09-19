using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace DTech.DataPersistence.Editor
{
	internal static class WindowsPlayerPrefsReader
	{
		private const string RegTool = "reg.exe";
		private const string Separator = "    ";
		private const string RegTypeMarker = Separator + "REG_";
		private const string BinaryType = "REG_BINARY";
		private const string HashMarker = "_h";

		private static readonly int _separatorLength = Separator.Length;

		public static string GetLocation(string company, string product)
		{
			return $"HKCU\\Software\\Unity\\UnityEditor\\{company}\\{product}";
		}

		public static bool TryRead(string company, string product, Dictionary<string, string> values, HashSet<string> unverifiedKeys, out string error)
		{
			string[] hives =
			{
				$"HKCU\\Software\\Unity\\UnityEditor\\{company}\\{product}",
				$"HKCU\\Software\\{company}\\{product}",
			};
			
			for (int i = hives.Length - 1; i >= 0; i--)
			{
				if (TryReadHive(hives[i], values, unverifiedKeys, out error))
				{
					return false;
				}
			}
			
			error = null;
			return true;
		}

		private static bool TryReadHive(string hive, Dictionary<string, string> values, HashSet<string> unverifiedKeys, out string error)
		{
			string arguments = $"query {ProcessRunner.Quote(hive)}";
			if (!ProcessRunner.TryRun(RegTool, arguments, out string output, out error))
			{
				return false;
			}

			string[] lines = output.Split('\n');
			for (int i = 0; i < lines.Length; i++)
			{
				ParseLine(lines[i], values, unverifiedKeys);
			}

			error = null;
			return true;
		}

		private static void ParseLine(string line, Dictionary<string, string> values, HashSet<string> unverifiedKeys)
		{
			if (string.IsNullOrWhiteSpace(line))
			{
				return;
			}

			line = line.TrimEnd('\r');
			int typeIndex = line.IndexOf(RegTypeMarker, StringComparison.Ordinal);
			if (typeIndex <= 0)
			{
				return;
			}

			string name = line.Substring(0, typeIndex).TrimStart();
			string remainder = line.Substring(typeIndex + _separatorLength);

			int dataIndex = remainder.IndexOf(Separator, StringComparison.Ordinal);
			if (dataIndex < 0)
			{
				return;
			}

			string type = remainder.Substring(0, dataIndex).Trim();
			string data = remainder.Substring(dataIndex).Trim();
			
			if (!string.Equals(type, BinaryType, StringComparison.Ordinal))
			{
				return;
			}

			if (!TryDecodeHex(data, out byte[] bytes))
			{
				return;
			}

			string value = Encoding.UTF8.GetString(bytes);
			string key = Demangle(name, unverifiedKeys);
			if (string.IsNullOrEmpty(key))
			{
				return;
			}

			values[key] = value;
		}

		private static bool TryDecodeHex(string data, out byte[] bytes)
		{
			bytes = null;

			if (string.IsNullOrEmpty(data) || (data.Length & 1) != 0)
			{
				return false;
			}

			int count = data.Length / 2;
			var buffer = new byte[count];

			for (int i = 0; i < count; i++)
			{
				if (!byte.TryParse(data.Substring(i * 2, 2), System.Globalization.NumberStyles.HexNumber,
						System.Globalization.CultureInfo.InvariantCulture, out byte value))
				{
					return false;
				}

				buffer[i] = value;
			}
			
			if (count > 0 && buffer[count - 1] == 0)
			{
				Array.Resize(ref buffer, count - 1);
			}

			bytes = buffer;
			return true;
		}
		
		private static string Demangle(string name, HashSet<string> unverifiedKeys)
		{
			if (string.IsNullOrEmpty(name))
			{
				return null;
			}

			int marker = name.LastIndexOf(HashMarker, StringComparison.Ordinal);
			string candidate = marker > 0 ? name.Substring(0, marker) : name;

			if (!PlayerPrefs.HasKey(candidate))
			{
				unverifiedKeys.Add(candidate);
			}

			return candidate;
		}
	}
}