using System;
using UnityEngine;

namespace DTech.DataPersistence.StorageProviders.Binary
{
	[Serializable]
	public struct FileProviderOptions
	{
		private const string DefaultFileExtension = ".bin";
		
		[field: SerializeField] public string FileExtension { get; private set; }
		
		public FileProviderOptions(string fileExtension)
		{
			if (string.IsNullOrEmpty(fileExtension))
			{
				Debug.LogError($"[{nameof(FileProviderOptions)}] {nameof(fileExtension)} is null or empty!");
				fileExtension = DefaultFileExtension;
			}

			FileExtension = fileExtension;
		}
	}
}