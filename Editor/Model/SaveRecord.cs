using System;

namespace DTech.DataPersistence.Editor
{
	internal sealed class SaveRecord
	{
		public SaveSource Source { get; set; }
		public string Key { get; set; }
		public string Location { get; set; }
		public string WritePath { get; set; }
		public string ScanRoot { get; set; }
		public string MutationError { get; set; }
		public string RawContent { get; set; }
		public bool ContentLoaded { get; set; }
		public bool HasEnvelope { get; set; }
		public bool CanEdit => string.IsNullOrEmpty(MutationError) && ContentLoaded && KeyVerified && HasEnvelope && Provider != null && Provider.CanEdit;
		public SaveInspectorProvider Provider { get; set; }
		public SaveInspectorContext Context => new SaveInspectorContext(Source, Key, Location, RawContent);
		public SaveEntity Envelope { get; set; }
		public bool IsCrypted { get; set; }
		public long LastWriteTime { get; set; }
		public DateTime DiskTimestamp { get; set; }
		public long DiskTicksUtcSnapshot { get; set; }
		public long SizeBytes { get; set; }
		public bool IsSystemKey { get; set; }
		public bool KeyVerified { get; set; } = true;
		public string ParseError { get; set; }
		
		public DateTime GetLastWriteDateTime()
		{
			return LastWriteTime > 0L && LastWriteTime <= DateTime.MaxValue.Ticks ? new DateTime(LastWriteTime) : DiskTimestamp;
		}

		public void ApplyEnvelope(SaveEntity entity)
		{
			HasEnvelope = true;
			Envelope = entity;
			IsCrypted = entity.IsCrypted;
			LastWriteTime = entity.LastWriteTime;
			ParseError = null;
		}
	}
}