using System.Collections.Generic;

namespace DTech.DataPersistence.Editor
{
	internal sealed class SaveScanResult
	{
		private readonly List<string> _notices = new List<string>();
		
		public List<SaveRecovery> Recoveries { get; } = new List<SaveRecovery>();
		public List<SaveRecord> Records { get; } = new List<SaveRecord>();
		public IReadOnlyList<string> Notices => _notices;

		public void AddNotice(string notice)
		{
			if (string.IsNullOrEmpty(notice))
			{
				return;
			}

			_notices.Add(notice);
		}
	}
}