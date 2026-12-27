using DTech.DataPersistence;
using DTech.DataPersistence.StorageProviders.Binary;
using NUnit.Framework;

namespace DataPersistence.Tests
{
	[TestFixture]
	internal sealed class FileStorageProviderTests : StorageProviderTests<FileStorageProvider>
	{
		protected override string TestSaveKey => "BinaryStorageProviderTests";
		
		protected override FileStorageProvider GetStorageProvider()
		{
			var options = new FileProviderOptions(".bin");
			return new FileStorageProvider(options);
		}
	}
}