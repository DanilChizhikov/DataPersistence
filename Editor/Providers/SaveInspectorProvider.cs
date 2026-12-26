using DTech.DataPersistence.Cryptographers.Aes;

namespace DTech.DataPersistence.Editor
{
	/// <summary>
	/// Explicitly opts matching saves into editor inspection. Implement in an Editor assembly
	/// with a parameterless constructor. Providers never need to read or write storage themselves.
	/// </summary>
	public abstract class SaveInspectorProvider
	{
		/// <summary>Identify only saves that use this provider's serializer and cryptographer.</summary>
		public abstract bool CanInspect(SaveInspectorContext context);

		/// <summary>The same envelope serializer used when constructing the runtime SaveService.</summary>
		public abstract ISerializer Serializer { get; }

		/// <summary>Override with false if the displayed format is not reversible.</summary>
		public virtual bool CanEdit => true;

		/// <summary>Override when the game uses a custom cryptographer.</summary>
		public virtual ICryptographer CreateCryptographer(string password)
		{
			return new AesCryptographer(new AesConfig(password));
		}

		/// <summary>Convert the decrypted serialized payload to readable text.</summary>
		public virtual string FormatPayload(SaveInspectorContext context, string serializedPayload)
		{
			return serializedPayload;
		}

		/// <summary>Convert edited display text back to serialized payload.</summary>
		public virtual string ParsePayload(SaveInspectorContext context, string displayValue)
		{
			return displayValue;
		}
	}
}
