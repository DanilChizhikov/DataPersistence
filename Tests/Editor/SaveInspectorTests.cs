using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using DTech.DataPersistence.Cryptographers.Aes;
using DTech.DataPersistence.Serializers;
using NUnit.Framework;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace DTech.DataPersistence.Editor.Tests
{
	internal sealed class SaveInspectorTests
	{
		private const string Password = "test-password";

		[TestCase("{\"Value\":\"{}\",\"IsCrypted\":false,\"LastWriteTime\":1}", true)]
		[TestCase("{\"Value\":\"{}\",\"IsCrypted\":false,\"LastWriteTime\":1,\"Extra\":0}", false)]
		[TestCase("{\"Nested\":{\"Value\":\"{}\",\"IsCrypted\":false,\"LastWriteTime\":1}}", false)]
		[TestCase("{\"Value\":\"{}\",\"IsCrypted\":false,\"LastWriteTime\":9223372036854775807}", false)]
		[TestCase("{\"Value\":\"{}\",\"IsCrypted\":0,\"LastWriteTime\":1}", false)]
		[TestCase("{\"Value\":\"{}\",\"IsCrypted\":false,\"LastWriteTime\":1,\"Value\":\"other\"}", false)]
		[TestCase("unknown", false)]
		public void BuiltinProvider_OnlyAcceptsKnownEnvelope(string raw, bool expected)
		{
			SaveRecord record = Record(raw);
			SaveEnvelopeParser.Apply(record);
			Assert.That(record.HasEnvelope, Is.EqualTo(expected));
			Assert.That(record.CanEdit, Is.EqualTo(expected));
			if (!expected)
			{
				Assert.That(record.ParseError, Does.Contain("SaveInspectorProvider"));
			}
		}

		[TestCase(false)]
		[TestCase(true)]
		public async Task CustomSerializer_RoundTripsThroughRuntimeAndInspector(bool encrypt)
		{
			var storage = new MemoryStorage();
			var crypto = new AesCryptographer(new AesConfig(Password));
			var service = new SaveService(new PrefixedSerializer(), crypto, storage);
			await service.SaveAsync("custom", new TestValue { Number = 1 }, encrypt);

			SaveRecord record = Record(storage.Value);
			SaveEnvelopeParser.Apply(record);
			Assert.That(record.Provider, Is.TypeOf<TestProvider>());
			Assert.That(record.IsCrypted, Is.EqualTo(encrypt));
			Assert.That(SaveEnvelopeParser.TryDecode(record, Password, out string value, out string error), Is.True, error);
			Assert.That(value, Is.EqualTo("{\"Number\":1}"));
			Assert.That(SaveEnvelopeParser.TryBuild(record, "{\"Number\":2}", encrypt, Password,
				out string edited, out error), Is.True, error);

			storage.Value = edited;
			TestValue loaded = await service.LoadAsync("custom", new TestValue(), encrypt);
			Assert.That(loaded.Number, Is.EqualTo(2));

			SaveRecord editedRecord = Record(edited);
			SaveEnvelopeParser.Apply(editedRecord);
			Assert.That(editedRecord.IsCrypted, Is.EqualTo(encrypt));
			Assert.That(editedRecord.Provider, Is.TypeOf<TestProvider>());
		}

		[Test]
		public void MultipleMatchingProviders_AreNotChosenArbitrarily()
		{
			var context = new SaveInspectorContext(SaveSource.File, "a", "a.save", "save64:example");
			Assert.That(SaveInspectorProviders.TryResolve(context, new SaveInspectorProvider[] { new TestProvider(), new TestProvider() },
				out SaveInspectorProvider provider, out string error), Is.False);
			Assert.That(provider, Is.Null);
			Assert.That(error, Does.Contain("Multiple"));
		}

		[Test]
		public void Writer_RejectsUnknownOrChangedFormatWithoutTouchingFile()
		{
			string path = Path.GetTempFileName();
			try
			{
				const string raw = "{\"Value\":\"{}\",\"IsCrypted\":false,\"LastWriteTime\":1}";
				File.WriteAllText(path, raw);
				SaveRecord record = Record(raw, path);
				SaveEnvelopeParser.Apply(record);
				Assert.That(SaveWriter.TryWrite(record, "unknown", out _), Is.False);
				Assert.That(File.ReadAllText(path), Is.EqualTo(raw));

				Assert.That(SaveEnvelopeParser.TryBuild(record, "{\"Number\":2}", false, Password,
					out string edited, out string error), Is.True, error);
				Assert.That(SaveWriter.TryWrite(record, edited, out error), Is.True, error);
				Assert.That(File.ReadAllText(path), Is.EqualTo(edited));
				Assert.That(record.Provider, Is.TypeOf<UnityJsonSaveInspectorProvider>());

				SaveRecord unknown = Record("unknown", path);
				SaveEnvelopeParser.Apply(unknown);
				Assert.That(SaveWriter.TryDelete(unknown, out _), Is.False);
				Assert.That(File.Exists(path), Is.True);
			}
			finally
			{
				File.Delete(path);
			}
		}

		[Test]
		public void DetailPanel_UnknownSaveIsReadOnlyAndExplainsProviderRequirement()
		{
			VisualElement root = CreateRoot();
			var panel = new SaveDetailPanel(root);
			SaveRecord record = Record("unknown");
			SaveEnvelopeParser.Apply(record);
			panel.SetRecord(record);
			Assert.That(root.Q<TextField>("editor-field").isReadOnly, Is.True);
			Assert.That(root.Q<ToolbarButton>("btn-save").enabledSelf, Is.False);
			Assert.That(root.Q<ToolbarButton>("btn-delete").enabledSelf, Is.False);
			Assert.That(root.Q<Label>("warning-label").text, Does.Contain("SaveInspectorProvider"));
		}

		[Test]
		public void DetailPanel_RestoresDirtyValueWithoutReplacingBaseline()
		{
			VisualElement root = CreateRoot();
			var panel = new SaveDetailPanel(root);
			SaveRecord record = Record("{\"Value\":\"{}\",\"IsCrypted\":false,\"LastWriteTime\":1}");
			SaveEnvelopeParser.Apply(record);
			panel.SetRecord(record);
			panel.RestoreBuffer(1, "{\"Number\":3}", false);

			Assert.That(panel.CurrentBuffer, Is.EqualTo("{\"Number\":3}"));
			Assert.That(panel.IsDirty, Is.True);
			Assert.That(root.Q<ToolbarButton>("btn-save").enabledSelf, Is.True);
		}

		private static VisualElement CreateRoot()
		{
			VisualTreeAsset asset = Resources.Load<VisualTreeAsset>("SaveExplorerWindow");
			Assert.That(asset, Is.Not.Null);
			return asset.CloneTree();
		}

		private static SaveRecord Record(string raw, string path = "a.save")
		{
			return new SaveRecord { Source = SaveSource.File, Key = "a", Location = path, WritePath = path,
				RawContent = raw, ContentLoaded = true, KeyVerified = true };
		}

		[Serializable]
		private class TestValue
		{
			public int Number;
		}

		private sealed class PrefixedSerializer : ISerializer
		{
			private readonly UnityJsonSerializer _json = new UnityJsonSerializer();
			public string Serialize(object value) => Encode(_json.Serialize(value));
			public T Deserialize<T>(string args) => _json.Deserialize<T>(Decode(args));

			public static string Encode(string value) => "save64:" + Convert.ToBase64String(Encoding.UTF8.GetBytes(value));
			public static string Decode(string value) => Encoding.UTF8.GetString(Convert.FromBase64String(value.Substring(7)));
		}

		private sealed class TestProvider : SaveInspectorProvider
		{
			public override bool CanInspect(SaveInspectorContext context) => context.RawContent.StartsWith("save64:", StringComparison.Ordinal);
			public override ISerializer Serializer => new PrefixedSerializer();
			public override string FormatPayload(SaveInspectorContext context, string payload) => PrefixedSerializer.Decode(payload);
			public override string ParsePayload(SaveInspectorContext context, string value) => PrefixedSerializer.Encode(value);
		}

		private sealed class MemoryStorage : IStorageProvider
		{
			public string Value;
			public bool ContainsKey(string key) => Value != null;
			public Task<bool> WriteAsync(string key, string value) { Value = value; return Task.FromResult(true); }
			public Task<StorageReadResponse> ReadAsync(string key, string defaultValue) =>
				Task.FromResult(new StorageReadResponse(true, Value ?? defaultValue));
			public void Remove(string key) => Value = null;
		}
	}
}
