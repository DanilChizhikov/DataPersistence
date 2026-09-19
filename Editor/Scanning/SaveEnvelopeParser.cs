using System;
using UnityEngine;

namespace DTech.DataPersistence.Editor
{
	internal static class SaveEnvelopeParser
	{
		private const string ValueField = "\"Value\"";
		private const string IsCryptedField = "\"IsCrypted\"";
		private const string LastWriteTimeField = "\"LastWriteTime\"";
		
		public static bool TryParse(string raw, out SaveEntity entity, out string error)
		{
			entity = default;

			if (string.IsNullOrWhiteSpace(raw))
			{
				error = "Empty content.";
				return false;
			}

			if (!LooksLikeJsonObject(raw))
			{
				error = "Not a JSON object.";
				return false;
			}

			if (raw.IndexOf(ValueField, StringComparison.Ordinal) < 0 ||
				raw.IndexOf(IsCryptedField, StringComparison.Ordinal) < 0 ||
				raw.IndexOf(LastWriteTimeField, StringComparison.Ordinal) < 0)
			{
				error = "Not a SaveEntity envelope.";
				return false;
			}

			try
			{
				entity = JsonUtility.FromJson<SaveEntity>(raw);
			}
			catch (Exception exception)
			{
				error = exception.Message;
				return false;
			}

			error = null;
			return true;
		}
		
		public static string BuildEnvelope(string value, bool isCrypted, long lastWriteTime)
		{
			var entity = new SaveEntity
			{
				Value = value,
				IsCrypted = isCrypted,
				LastWriteTime = lastWriteTime,
			};

			return JsonUtility.ToJson(entity);
		}

		public static bool LooksLikeJsonObject(string raw)
		{
			if (string.IsNullOrEmpty(raw))
			{
				return false;
			}

			for (int i = 0; i < raw.Length; i++)
			{
				char symbol = raw[i];
				if (char.IsWhiteSpace(symbol))
				{
					continue;
				}

				return symbol == '{';
			}

			return false;
		}
	}
}