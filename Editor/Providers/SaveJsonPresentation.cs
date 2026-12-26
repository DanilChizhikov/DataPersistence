using System;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Xml;

namespace DTech.DataPersistence.Editor
{
	internal static class SaveJsonPresentation
	{
		private const int MaxDepth = 64;
		private const int MaxOutputLength = 4 * 1024 * 1024;

		public static string Format(string value, bool pretty)
		{
			if (string.IsNullOrWhiteSpace(value))
			{
				return value;
			}

			string trimmed = value.Trim();
			if (trimmed[0] != '{' && trimmed[0] != '[')
			{
				return value;
			}

			// Validate first. Only whitespace outside JSON strings is changed; numeric
			// lexemes, escape sequences, key order and strings remain untouched.
			if (!IsValidJson(trimmed))
			{
				return value;
			}

			var output = new StringBuilder(value.Length);
			int depth = 0;
			bool quoted = false;
			bool escaped = false;
			char previous = '\0';

			foreach (char symbol in trimmed)
			{
				if (quoted)
				{
					output.Append(symbol);
					if (escaped)
					{
						escaped = false;
					}
					else if (symbol == '\\')
					{
						escaped = true;
					}
					else if (symbol == '"')
					{
						quoted = false;
						previous = symbol;
					}
				}
				else if (!char.IsWhiteSpace(symbol))
				{
					if (symbol == '}' || symbol == ']')
					{
						depth--;
						if (pretty && previous != '{' && previous != '[')
						{
							Indent(output, depth);
						}
					}
					else if (pretty && (previous == '{' || previous == '[' || previous == ','))
					{
						Indent(output, depth);
					}

					output.Append(symbol);
					previous = symbol;
					switch (symbol)
					{
						case '"':
							quoted = true;
							break;
						case '{':
						case '[':
							depth++;
							break;
						case ':' when pretty:
							output.Append(' ');
							break;
					}
				}

				if (depth > MaxDepth || output.Length > MaxOutputLength)
				{
					return value;
				}
			}

			return output.ToString();
		}

		private static void Indent(StringBuilder output, int depth)
		{
			output.Append('\n').Append(' ', depth * 2);
		}

		private static bool IsValidJson(string value)
		{
			try
			{
				var quotas = new XmlDictionaryReaderQuotas
				{
					MaxDepth = MaxDepth + 1,
					MaxStringContentLength = MaxOutputLength,
					MaxArrayLength = MaxOutputLength,
					MaxBytesPerRead = 4096,
					MaxNameTableCharCount = MaxOutputLength,
				};
				using XmlDictionaryReader reader = JsonReaderWriterFactory.CreateJsonReader(Encoding.UTF8.GetBytes(value), quotas);
				while (reader.Read())
				{
				}
				return true;
			}
			catch (XmlException)
			{
				return false;
			}
			catch (System.Runtime.Serialization.SerializationException)
			{
				return false;
			}
		}
	}
}
