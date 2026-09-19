using System;
using System.Collections.Generic;
using System.IO;
using System.Xml;
using System.Xml.Linq;

namespace DTech.DataPersistence.Editor
{
	internal static class MacPlayerPrefsReader
	{
		private const string DefaultsTool = "/usr/bin/defaults";

		public static string GetLocation(string company, string product)
		{
			return $"~/Library/Preferences/{GetDomain(company, product)}.plist";
		}

		public static bool TryRead(string company, string product, Dictionary<string, string> values, out string error)
		{
			string domain = GetDomain(company, product);
			string arguments = $"export {ProcessRunner.Quote(domain)} -";

			if (!ProcessRunner.TryRun(DefaultsTool, arguments, out string output, out error))
			{
				return false;
			}

			return TryParsePlist(output, values, out error);
		}
		
		private static string GetDomain(string company, string product)
		{
			return $"unity.{company}.{product}";
		}

		private static bool TryParsePlist(string xml, Dictionary<string, string> values, out string error)
		{
			if (string.IsNullOrWhiteSpace(xml))
			{
				error = null;
				return true;
			}

			XDocument document;

			try
			{
				var settings = new XmlReaderSettings
				{
					DtdProcessing = DtdProcessing.Ignore,
					XmlResolver = null,
				};

				using var stringReader = new StringReader(xml);
				using XmlReader reader = XmlReader.Create(stringReader, settings);
				document = XDocument.Load(reader);
			}
			catch (Exception exception)
			{
				error = $"Failed to parse plist: {exception.Message}";
				return false;
			}

			XElement root = document.Root;
			XElement dictionary = root?.Element("dict");
			if (dictionary == null)
			{
				error = null;
				return true;
			}

			string pendingKey = null;
			foreach (XElement element in dictionary.Elements())
			{
				if (element.Name == "key")
				{
					pendingKey = element.Value;
					continue;
				}

				if (pendingKey == null)
				{
					continue;
				}
				
				if (element.Name == "string")
				{
					values[pendingKey] = element.Value;
				}

				pendingKey = null;
			}

			error = null;
			return true;
		}
	}
}