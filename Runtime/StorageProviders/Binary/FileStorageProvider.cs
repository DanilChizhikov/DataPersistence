using System;
using System.IO;
using System.Threading.Tasks;
using UnityEngine;

namespace DTech.DataPersistence.StorageProviders.Binary
{
	public sealed class FileStorageProvider : IStorageProvider
	{
		private readonly FileProviderOptions _options;

		public FileStorageProvider(FileProviderOptions options)
		{
			_options = options;
		}
		
		public bool ContainsKey(string key)
		{
			string filePath = GetFilePath(key);
			return File.Exists(filePath);
		}

		public async Task<bool> WriteAsync(string key, string value)
		{
			string filePath = GetFilePath(key);
			bool result = false;
			
			try
			{
				await File.WriteAllTextAsync(filePath, value);
				result = true;
			}
			catch (Exception exception)
			{
				Debug.LogError($"[{nameof(FileStorageProvider)}] Failed to write to file: {filePath} with exception: {exception}");
			}

			return result;
		}

		public async Task<StorageReadResponse> ReadAsync(string key, string defaultValue)
		{
			string filePath = GetFilePath(key);
			if (!File.Exists(filePath))
			{
				await WriteAsync(key, defaultValue);
				return new StorageReadResponse(true, defaultValue);
			}
			
			try
			{
				string result = await File.ReadAllTextAsync(filePath);
				return new StorageReadResponse(true, result);
			}
			catch (Exception exception)
			{
				Debug.LogError($"[{nameof(FileStorageProvider)}] Failed to read from file: {filePath} with exception: {exception}");
				return new StorageReadResponse(false, defaultValue, $"Failed to read from file: {filePath} with exception: {exception}");
			}
		}

		public void Remove(string key)
		{
			if (!ContainsKey(key))
			{
				return;
			}

			string filePath = GetFilePath(key);
			File.Delete(filePath);
		}

		private string GetFilePath(string key) => Path.Combine(Application.persistentDataPath, $"{key}.{_options.FileExtension.Replace(".", "")}");
	}
}