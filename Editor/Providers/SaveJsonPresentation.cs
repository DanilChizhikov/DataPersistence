using System;
using System.Text;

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
			if (!IsValidJson(value))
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

		internal static bool IsValidJson(string value)
		{
			return !string.IsNullOrEmpty(value) && value.Length <= MaxOutputLength &&
				new JsonSyntax(value).ReadDocument();
		}

		// A syntax-only reader keeps the original tokens intact and avoids accepting
		// permissive deserializer extensions (trailing commas, unquoted keys or NaN).
		private sealed class JsonSyntax
		{
			private readonly string _text;
			private int _position;

			public JsonSyntax(string text)
			{
				_text = text;
			}

			public bool ReadDocument()
			{
				SkipWhitespace();
				if (Peek() != '{' && Peek() != '[')
				{
					return false;
				}

				if (!ReadValue(0))
				{
					return false;
				}

				SkipWhitespace();
				return _position == _text.Length;
			}

			private bool ReadValue(int depth)
			{
				SkipWhitespace();
				if (depth > MaxDepth)
				{
					return false;
				}

				switch (Peek())
				{
					case '{': return ReadContainer('}', true, depth);
					case '[': return ReadContainer(']', false, depth);
					case '"': return ReadString();
					case 't': return ReadLiteral("true");
					case 'f': return ReadLiteral("false");
					case 'n': return ReadLiteral("null");
					default: return ReadNumber();
				}
			}

			private bool ReadContainer(char close, bool isObject, int depth)
			{
				_position++;
				SkipWhitespace();
				if (Consume(close))
				{
					return true;
				}

				do
				{
					SkipWhitespace();
					if (isObject)
					{
						if (!ReadString())
						{
							return false;
						}
						SkipWhitespace();
						if (!Consume(':'))
						{
							return false;
						}
					}

					if (!ReadValue(depth + 1))
					{
						return false;
					}

					SkipWhitespace();
					if (Consume(close))
					{
						return true;
					}
				}
				while (Consume(','));

				return false;
			}

			private bool ReadString()
			{
				if (!Consume('"'))
				{
					return false;
				}

				while (_position < _text.Length)
				{
					char symbol = _text[_position++];
					if (symbol == '"')
					{
						return true;
					}

					if (symbol < ' ')
					{
						return false;
					}

					if (symbol != '\\')
					{
						continue;
					}

					char escape = Peek();
					if (escape == 'u')
					{
						_position++;
						for (int i = 0; i < 4; i++)
						{
							char digit = Peek();
							if (!IsDigit(digit) && !(digit >= 'A' && digit <= 'F') && !(digit >= 'a' && digit <= 'f'))
							{
								return false;
							}
							_position++;
						}
					}
					else if (escape == '"' || escape == '\\' || escape == '/' || escape == 'b' ||
						escape == 'f' || escape == 'n' || escape == 'r' || escape == 't')
					{
						_position++;
					}
					else
					{
						return false;
					}
				}

				return false;
			}

			private bool ReadNumber()
			{
				Consume('-');
				if (!Consume('0') && !ReadDigits())
				{
					return false;
				}

				if (Consume('.') && !ReadDigits())
				{
					return false;
				}

				if (Consume('e') || Consume('E'))
				{
					if (!Consume('+'))
					{
						Consume('-');
					}

					if (!ReadDigits())
					{
						return false;
					}
				}

				return true;
			}

			private bool ReadDigits()
			{
				int start = _position;
				while (IsDigit(Peek()))
				{
					_position++;
				}

				return _position > start;
			}

			private bool ReadLiteral(string literal)
			{
				foreach (char expected in literal)
				{
					if (!Consume(expected))
					{
						return false;
					}
				}

				return true;
			}

			private char Peek()
			{
				return _position < _text.Length ? _text[_position] : '\0';
			}

			private bool Consume(char symbol)
			{
				if (_position >= _text.Length || _text[_position] != symbol)
				{
					return false;
				}

				_position++;
				return true;
			}

			private void SkipWhitespace()
			{
				while (Peek() == ' ' || Peek() == '\t' || Peek() == '\r' || Peek() == '\n')
				{
					_position++;
				}
			}

			private static bool IsDigit(char symbol)
			{
				return symbol >= '0' && symbol <= '9';
			}
		}
	}
}
