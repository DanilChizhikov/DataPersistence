namespace DTech.DataPersistence.Editor
{
	/// <summary>The read-only input used by an editor provider to identify a save.</summary>
	public readonly struct SaveInspectorContext
	{
		public SaveSource Source { get; }
		public string Key { get; }
		public string Location { get; }
		public string RawContent { get; }

		public SaveInspectorContext(SaveSource source, string key, string location, string rawContent)
		{
			Source = source;
			Key = key;
			Location = location;
			RawContent = rawContent;
		}
	}
}
