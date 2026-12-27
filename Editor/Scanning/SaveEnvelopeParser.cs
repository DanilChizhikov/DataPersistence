using System;

namespace DTech.DataPersistence.Editor
{
	internal static class SaveEnvelopeParser
	{
		public static void Apply(SaveRecord record)
		{
			record.Provider = null;
			record.HasEnvelope = false;
			record.IsCrypted = false;
			record.LastWriteTime = 0L;
			record.Envelope = default;

			if (!SaveInspectorProviders.TryResolve(record.Context, out SaveInspectorProvider provider, out string error)
				|| !TryParse(provider, record.Context, out SaveEntity entity, out error))
			{
				record.ParseError = error;
				return;
			}

			record.Provider = provider;
			record.ApplyEnvelope(entity);
		}

		public static bool TryParse(SaveInspectorProvider provider, SaveInspectorContext context,
			out SaveEntity entity, out string error)
		{
			entity = default;
			if (provider == null)
			{
				error = "A SaveInspectorProvider is required for this format.";
				return false;
			}

			try
			{
				if (!provider.CanInspect(context))
				{
					error = "The edited content does not match the selected Save Inspector provider.";
					return false;
				}

				entity = provider.Serializer.Deserialize<SaveEntity>(context.RawContent);
				if (entity.Value == null || entity.LastWriteTime < 0 || entity.LastWriteTime > DateTime.MaxValue.Ticks)
				{
					error = "The provider did not deserialize a valid SaveEntity envelope.";
					return false;
				}
			}
			catch (Exception)
			{
				error = "The Save Inspector provider could not deserialize this envelope.";
				return false;
			}

			error = null;
			return true;
		}

		public static bool TryDecode(SaveRecord record, string password, out string displayValue, out string error)
		{
			displayValue = null;
			try
			{
				string payload = record.Envelope.Value;
				if (record.IsCrypted)
				{
					payload = record.Provider.CreateCryptographer(password).Decrypt(payload);
				}

				displayValue = record.Provider.FormatPayload(record.Context, payload);
				if (displayValue == null)
				{
					throw new InvalidOperationException();
				}
			}
			catch (Exception)
			{
				error = "The provider could not display this payload. Check the password or provider implementation.";
				return false;
			}

			error = null;
			return true;
		}

		public static bool TryBuild(SaveRecord record, string displayValue, bool encrypt, string password,
			out string content, out string error)
		{
			content = null;
			if (!record.CanEdit)
			{
				error = "This save is read-only. A matching editable SaveInspectorProvider is required.";
				return false;
			}

			try
			{
				string payload = record.Provider.ParsePayload(record.Context, displayValue);
				if (payload == null)
				{
					throw new InvalidOperationException();
				}

				if (encrypt)
				{
					payload = record.Provider.CreateCryptographer(password).Encrypt(payload);
				}

				content = record.Provider.Serializer.Serialize(new SaveEntity
				{
					Value = payload,
					IsCrypted = encrypt,
					LastWriteTime = DateTime.Now.Ticks,
				});
			}
			catch (FormatException) when (record.Provider is UnityJsonSaveInspectorProvider)
			{
				error = "Value must contain valid JSON (object or array) within the supported size and depth.";
				return false;
			}
			catch (Exception)
			{
				error = "The provider could not encode the edited payload. Check the value, password and provider implementation.";
				return false;
			}

			error = null;
			return true;
		}
	}
}
