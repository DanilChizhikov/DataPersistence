using System;
using System.Globalization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using DTech.DataPersistence.Serializers;

namespace DTech.DataPersistence.Editor
{
	internal sealed class UnityJsonSaveInspectorProvider : SaveInspectorProvider
	{
		private readonly ISerializer _serializer = new UnityJsonSerializer();

		public override ISerializer Serializer => _serializer;

		public override string FormatPayload(SaveInspectorContext context, string serializedPayload)
		{
			return SaveJsonPresentation.Format(serializedPayload, true);
		}

		public override string ParsePayload(SaveInspectorContext context, string displayValue)
		{
			if (!SaveJsonPresentation.IsValidJson(displayValue))
			{
				throw new FormatException("Value must contain a valid JSON object or array.");
			}

			return SaveJsonPresentation.Format(displayValue, false);
		}


		public override bool CanInspect(SaveInspectorContext context)
		{
			if (string.IsNullOrWhiteSpace(context.RawContent) || !context.RawContent.TrimStart().StartsWith("{", StringComparison.Ordinal))
			{
				return false;
			}

			// Reject extra, missing or nested fields: reserializing an unknown envelope could lose data.
			try
			{
				using XmlDictionaryReader reader = JsonReaderWriterFactory.CreateJsonReader(
					Encoding.UTF8.GetBytes(context.RawContent), XmlDictionaryReaderQuotas.Max);
				XElement root = XDocument.Load(reader).Root;
				if (root == null || (string)root.Attribute("type") != "object")
				{
					return false;
				}

				bool hasValue = false;
				bool hasCrypted = false;
				bool hasTimestamp = false;
				foreach (XElement field in root.Elements())
				{
					string type = (string)field.Attribute("type");
					switch (field.Name.LocalName)
					{
						case "Value" when !hasValue && type == "string":
							hasValue = true;
							break;
						case "IsCrypted" when !hasCrypted && type == "boolean":
							hasCrypted = true;
							break;
						case "LastWriteTime" when !hasTimestamp && type == "number":
							if (!long.TryParse(field.Value, NumberStyles.None, CultureInfo.InvariantCulture, out long ticks)
								|| ticks < 0 || ticks > DateTime.MaxValue.Ticks)
							{
								return false;
							}
							hasTimestamp = true;
							break;
						default:
							return false;
					}
				}

				return hasValue && hasCrypted && hasTimestamp;
			}
			catch (XmlException)
			{
				return false;
			}
		}
	}
}
