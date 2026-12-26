using System;
using System.IO;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using System.Threading.Tasks;
using DTech.DataPersistence.Cryptographers.Aes;
using DTech.DataPersistence.Serializers;
using NUnit.Framework;
using Microsoft.Win32;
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

		[TestCase(false)]
		[TestCase(true)]
		public void Writer_RevalidatesCurrentFileBeforeWriteAndDelete(bool otherKnownProvider)
		{
			string path = Path.GetTempFileName();
			try
			{
				const string original = "{\"Value\":\"{}\",\"IsCrypted\":false,\"LastWriteTime\":1}";
				File.WriteAllText(path, original);
				SaveRecord record = Record(original, path);
				SaveEnvelopeParser.Apply(record);
				Assert.That(record.CanEdit, Is.True);

				string replacement = otherKnownProvider
					? PrefixedSerializer.Encode(original)
					: "not a supported save";
				File.WriteAllText(path, replacement);

				Assert.That(SaveWriter.TryWrite(record, original, out _, expectedCurrent: replacement), Is.False);
				Assert.That(SaveWriter.TryDelete(record, out _), Is.False);
				Assert.That(File.ReadAllText(path), Is.EqualTo(replacement));
			}
			finally
			{
				File.Delete(path);
			}
		}

		[Test]
		public void Writer_DeleteOnlyRemovesVerifiedQuarantinedFile()
		{
			string path = Path.GetTempFileName();
			string quarantine = null;
			try
			{
				const string original = "{\"Value\":\"{}\",\"IsCrypted\":false,\"LastWriteTime\":1}";
				const string replacement = "new save created after the move";
				File.WriteAllText(path, original);
				SaveRecord record = Record(original, path);
				SaveEnvelopeParser.Apply(record);

				Assert.That(SaveWriter.TryDeleteFile(record, out string error, moved =>
				{
					quarantine = moved;
					File.WriteAllText(path, replacement);
				}), Is.True, error);
				Assert.That(File.ReadAllText(path), Is.EqualTo(replacement));
				Assert.That(File.Exists(quarantine), Is.False);
			}
			finally
			{
				File.Delete(path);
				if (quarantine != null)
				{
					File.Delete(quarantine);
				}
			}
		}

		[TestCase(false)]
		[TestCase(true)]
		public void Writer_RestoresUnverifiedQuarantineWithoutOverwritingReplacement(bool restoreConflict)
		{
			string path = Path.GetTempFileName();
			string quarantine = null;
			try
			{
				const string original = "{\"Value\":\"{}\",\"IsCrypted\":false,\"LastWriteTime\":1}";
				const string unknown = "unknown format replaces the scanned save";
				const string replacement = "new save created while the unknown format was quarantined";
				File.WriteAllText(path, original);
				SaveRecord record = Record(original, path);
				SaveEnvelopeParser.Apply(record);
				File.WriteAllText(path, unknown);

				Assert.That(SaveWriter.TryDeleteFile(record, out string error, moved =>
				{
					quarantine = moved;
					if (restoreConflict)
					{
						File.WriteAllText(path, replacement);
					}
				}), Is.False);

				Assert.That(File.ReadAllText(path), Is.EqualTo(restoreConflict ? replacement : unknown));
				if (restoreConflict)
				{
					Assert.That(File.ReadAllText(quarantine), Is.EqualTo(unknown));
					Assert.That(error, Does.Contain(quarantine));
				}
				else
				{
					Assert.That(File.Exists(quarantine), Is.False);
				}
			}
			finally
			{
				File.Delete(path);
				if (quarantine != null)
				{
					File.Delete(quarantine);
				}
			}
		}

		[Test]
		public void Writer_RequiresExplicitRecreationAndOverwrite()
		{
			string path = Path.GetTempFileName();
			try
			{
				const string raw = "{\"Value\":\"{}\",\"IsCrypted\":false,\"LastWriteTime\":1}";
				const string changed = "{\"Value\":\"different\",\"IsCrypted\":false,\"LastWriteTime\":2}";
				File.WriteAllText(path, raw);
				SaveRecord record = Record(raw, path);
				SaveEnvelopeParser.Apply(record);
				File.Delete(path);
				Assert.That(SaveWriter.TryWrite(record, raw, out _), Is.False);
				Assert.That(File.Exists(path), Is.False);
				Assert.That(SaveWriter.TryWrite(record, raw, out _, allowRecreate: true), Is.True);
				File.WriteAllText(path, changed);
				Assert.That(SaveWriter.TryWrite(record, raw, out _), Is.False);
				Assert.That(File.ReadAllText(path), Is.EqualTo(changed));
				Assert.That(SaveWriter.TryWrite(record, raw, out _, expectedCurrent: changed), Is.True);
				Assert.That(File.ReadAllText(path), Is.EqualTo(raw));
			}
			finally
			{
				File.Delete(path);
			}
		}

		[TestCase(false)]
		[TestCase(true)]
		public void Writer_RevalidatesPlayerPrefsBeforeWriteAndDelete(bool otherKnownProvider)
		{
			string key = "DataPersistence.Tests." + Guid.NewGuid().ToString("N");
			try
			{
				const string raw = "{\"Value\":\"{}\",\"IsCrypted\":false,\"LastWriteTime\":1}";
				PlayerPrefs.SetString(key, raw);
				SaveRecord record = Record(raw);
				record.Source = SaveSource.PlayerPrefs;
				record.Key = key;
				SaveEnvelopeParser.Apply(record);
				string replacement = otherKnownProvider ? PrefixedSerializer.Encode(raw) : "unknown";
				PlayerPrefs.SetString(key, replacement);
				Assert.That(SaveWriter.TryWrite(record, raw, out _, expectedCurrent: replacement), Is.False);
				Assert.That(SaveWriter.TryDelete(record, out _), Is.False);
				Assert.That(PlayerPrefs.GetString(key), Is.EqualTo(replacement));
			}
			finally
			{
				PlayerPrefs.DeleteKey(key);
				PlayerPrefs.Save();
			}
		}

		[TestCase(false)]
		[TestCase(true)]
		public void Writer_DeleteRejectsChangedValidEnvelope(bool playerPrefs)
		{
			const string original = "{\"Value\":\"{}\",\"IsCrypted\":false,\"LastWriteTime\":1}";
			const string newer = "{\"Value\":\"{}\",\"IsCrypted\":false,\"LastWriteTime\":2}";
			string path = Path.GetTempFileName();
			string key = "DataPersistence.Tests." + Guid.NewGuid().ToString("N");
			try
			{
				SaveRecord record = Record(original, path);
				if (playerPrefs)
				{
					record.Source = SaveSource.PlayerPrefs;
					record.Key = key;
					PlayerPrefs.SetString(key, newer);
				}
				else
				{
					File.WriteAllText(path, newer);
				}
				SaveEnvelopeParser.Apply(record);

				Assert.That(SaveWriter.TryDelete(record, out string error), Is.False);
				Assert.That(error, Does.Contain("changed"));
				Assert.That(playerPrefs ? PlayerPrefs.GetString(key) : File.ReadAllText(path), Is.EqualTo(newer));
			}
			finally
			{
				File.Delete(path);
				PlayerPrefs.DeleteKey(key);
				PlayerPrefs.Save();
			}
		}

		[TestCase(false)]
		[TestCase(true)]
		public void Writer_FailedPublishPreservesOriginalAndConcurrentReplacement(bool recreate)
		{
			const string original = "{\"Value\":\"{}\",\"IsCrypted\":false,\"LastWriteTime\":1}";
			const string edited = "{\"Value\":\"{}\",\"IsCrypted\":false,\"LastWriteTime\":2}";
			const string newer = "{\"Value\":\"{}\",\"IsCrypted\":false,\"LastWriteTime\":3}";
			string path = Path.GetTempFileName();
			string recovery = null;
			try
			{
				File.WriteAllText(path, original);
				SaveRecord record = Record(original, path);
				SaveEnvelopeParser.Apply(record);
				if (recreate)
				{
					File.Delete(path);
				}

				Assert.That(SaveWriter.TryWriteFile(record, edited, recreate, original, out string error,
					onStaged: _ =>
					{
						if (recreate)
						{
							File.WriteAllText(path, newer);
						}
					},
					onQuarantined: moved =>
					{
						recovery = moved;
						File.WriteAllText(path, newer);
					}), Is.False);
				Assert.That(File.ReadAllText(path), Is.EqualTo(newer));
				if (!recreate)
				{
					Assert.That(File.ReadAllText(recovery), Is.EqualTo(original));
					Assert.That(error, Does.Contain(recovery));
				}
			}
			finally
			{
				File.Delete(path);
				if (recovery != null)
				{
					File.Delete(recovery);
				}
			}
		}

		[TestCase(false)]
		[TestCase(true)]
		public void Writer_FailureBeforeOrDuringPublishKeepsOriginal(bool failBeforeMove)
		{
			const string original = "{\"Value\":\"{}\",\"IsCrypted\":false,\"LastWriteTime\":1}";
			const string edited = "{\"Value\":\"{}\",\"IsCrypted\":false,\"LastWriteTime\":2}";
			string path = Path.GetTempFileName();
			string staged = null;
			string recovery = null;
			try
			{
				File.WriteAllText(path, original);
				SaveRecord record = Record(original, path);
				SaveEnvelopeParser.Apply(record);
				Assert.That(SaveWriter.TryWriteFile(record, edited, false, original, out _, onStaged: pending =>
				{
					staged = pending;
					if (failBeforeMove)
					{
						throw new IOException("Simulated write/flush failure.");
					}
				}, onQuarantined: moved =>
				{
					recovery = moved;
					File.Delete(staged);
				}), Is.False);
				Assert.That(File.ReadAllText(path), Is.EqualTo(original));
				Assert.That(File.Exists(staged), Is.False);
				if (recovery != null)
				{
					Assert.That(File.Exists(recovery), Is.False);
				}
			}
			finally
			{
				File.Delete(path);
				if (staged != null) File.Delete(staged);
				if (recovery != null) File.Delete(recovery);
			}
		}

		[Test]
		public void Writer_ConfirmedOverwriteDoesNotAcceptLaterSnapshot()
		{
			const string original = "{\"Value\":\"{}\",\"IsCrypted\":false,\"LastWriteTime\":1}";
			const string confirmed = "{\"Value\":\"{}\",\"IsCrypted\":false,\"LastWriteTime\":2}";
			const string newer = "{\"Value\":\"{}\",\"IsCrypted\":false,\"LastWriteTime\":3}";
			string path = Path.GetTempFileName();
			try
			{
				SaveRecord record = Record(original, path);
				SaveEnvelopeParser.Apply(record);
				File.WriteAllText(path, confirmed);
				Assert.That(SaveWriter.TryReadCurrent(record, out string snapshot, out string error), Is.True, error);
				File.WriteAllText(path, newer);
				Assert.That(SaveWriter.TryWrite(record, original, out error, expectedCurrent: snapshot), Is.False);
				Assert.That(File.ReadAllText(path), Is.EqualTo(newer));
			}
			finally
			{
				File.Delete(path);
			}
		}

		[Test]
		public void WindowsPrefs_VerifiesHashSuffixAndExactValueWithoutStandaloneHive()
		{
			Assert.That(WindowsPlayerPrefsReader.GetLocation("Company", "Product"),
				Is.EqualTo(@"HKCU\Software\Unity\UnityEditor\Company\Product"));
			var values = new Dictionary<string, string>();
			var unverified = new HashSet<string>();
			byte[] equal = Encoding.UTF8.GetBytes("expected\0");
			byte[] different = Encoding.UTF8.GetBytes("standalone\0");
			WindowsPlayerPrefsReader.AddValue("hero_h123", equal, values, unverified, _ => "expected");
			Assert.That(values["hero"], Is.EqualTo("expected"));
			Assert.That(unverified.Contains("hero"), Is.False);
			WindowsPlayerPrefsReader.AddValue("other_h99", different, values, unverified, _ => "expected");
			Assert.That(unverified.Contains("other"), Is.True);
			WindowsPlayerPrefsReader.AddValue("hero_h124", equal, values, unverified, _ => "expected");
			Assert.That(unverified.Contains("hero"), Is.True);
			WindowsPlayerPrefsReader.AddValue("literal_hsuffix", equal, values, unverified, _ => "expected");
			Assert.That(values.ContainsKey("literal_hsuffix"), Is.True);
		}

		[Test]
		public void WindowsPrefs_EnumeratesOnlyEditorRegistryHive()
		{
			if (Application.platform != RuntimePlatform.WindowsEditor)
			{
				Assert.Ignore("The real Windows registry is available only on the Windows editor.");
			}

			string company = "DataPersistence.Tests." + Guid.NewGuid().ToString("N");
			const string product = "Fixture";
			string playerKey = $@"Software\{company}\{product}";
			string editorKey = $@"Software\Unity\UnityEditor\{company}\{product}";
			using RegistryKey root = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Default);
			try
			{
				using (RegistryKey standalone = root.CreateSubKey(playerKey))
				{
					standalone.SetValue("hero_h123", Encoding.UTF8.GetBytes("standalone\0"), RegistryValueKind.Binary);
				}

				var values = new Dictionary<string, string>();
				var unverified = new HashSet<string>();
				Assert.That(WindowsPlayerPrefsReader.TryRead(company, product, values, unverified, out string error),
					Is.True, error);
				Assert.That(values, Is.Empty);

				using (RegistryKey editor = root.CreateSubKey(editorKey))
				{
					editor.SetValue("hero_h123", Encoding.UTF8.GetBytes("editor\0"), RegistryValueKind.Binary);
				}

				Assert.That(WindowsPlayerPrefsReader.TryRead(company, product, values, unverified, out error),
					Is.True, error);
				Assert.That(values["hero"], Is.EqualTo("editor"));
				Assert.That(unverified.Contains("hero"), Is.True);
			}
			finally
			{
				root.DeleteSubKeyTree($@"Software\{company}", false);
				root.DeleteSubKeyTree($@"Software\Unity\UnityEditor\{company}", false);
			}
		}

		[Test]
		public void ProcessRunner_DrainsBothPipesAndTimesOut()
		{
			if (Application.platform == RuntimePlatform.WindowsEditor)
			{
				Assert.Ignore("This process fixture uses the POSIX shell.");
			}

			string flood = ProcessRunner.Quote("i=0; while [ $i -lt 10000 ]; do echo stderr-line >&2; i=$((i+1)); done; echo done");
			Assert.That(ProcessRunner.TryRun("/bin/sh", "-c " + flood, out string output, out string error),
				Is.True, error);
			Assert.That(output.Trim(), Is.EqualTo("done"));

			var timer = Stopwatch.StartNew();
			string wait = ProcessRunner.Quote("exec /bin/sleep 10");
			Assert.That(ProcessRunner.TryRun("/bin/sh", "-c " + wait, out _, out error, 200), Is.False);
			Assert.That(error, Does.Contain("timed out"));
			Assert.That(timer.ElapsedMilliseconds, Is.LessThan(3000));
		}

		[TestCase("{bad")]
		[TestCase("{\"x\":")]
		[TestCase("{\"x\":1,}")]
		[TestCase("{\"x\":01}")]
		[TestCase("{\"x\":1e}")]
		[TestCase("{\"x\":NaN}")]
		[TestCase("{\"x\":\"\\q\"}")]
		[TestCase("{}junk")]
		[TestCase("not json")]
		public void BuiltinValue_RejectsMalformedPayload(string input)
		{
			SaveRecord record = Record("{\"Value\":\"{}\",\"IsCrypted\":false,\"LastWriteTime\":1}");
			SaveEnvelopeParser.Apply(record);
			Assert.That(SaveEnvelopeParser.TryBuild(record, input, false, Password, out string content, out string error),
				Is.False);
			Assert.That(content, Is.Null);
			Assert.That(error, Does.Contain("valid JSON"));
			Assert.That(SaveJsonPresentation.Format(input, true), Is.EqualTo(input));
		}

		[Test]
		public void DetailPanel_DoesNotRestoreValueFromDifferentProvider()
		{
			VisualElement root = CreateRoot();
			var panel = new SaveDetailPanel(root);
			const string raw = "{\"Value\":\"{}\",\"IsCrypted\":false,\"LastWriteTime\":1}";
			SaveRecord original = Record(raw);
			SaveEnvelopeParser.Apply(original);
			SaveRecord replacement = Record(PrefixedSerializer.Encode(raw.Replace("\"Value\":\"{}\"", "\"Value\":\"save64:e30=\"")));
			SaveEnvelopeParser.Apply(replacement);
			panel.SetRecord(replacement);
			string before = panel.CurrentBuffer;
			Assert.That(panel.RestoreBuffer(1, "{\"Number\":3}", false, original.Provider.GetType().AssemblyQualifiedName), Is.False);
			Assert.That(panel.CurrentBuffer, Is.EqualTo(before));
			Assert.That(panel.IsDirty, Is.False);
			Assert.That(root.Q<ToolbarButton>("btn-save").enabledSelf, Is.False);
		}

		[Test]
		public void BuiltinValue_FormatsJsonWithoutChangingTokensOrMarkingDirty()
		{
			const string payload = "{\"Name\":\"a, {b} \\\"quote\\\"\",\"Data\":[1.0e-02,{},[]]}";
			string pretty = SaveJsonPresentation.Format(payload, true);
			Assert.That(pretty, Does.Contain("\n  \"Name\": "));
			Assert.That(SaveJsonPresentation.Format(pretty, false), Is.EqualTo(payload));
			Assert.That(SaveJsonPresentation.Format("not json", true), Is.EqualTo("not json"));
			Assert.That(SaveJsonPresentation.Format("{bad", true), Is.EqualTo("{bad"));

			VisualElement root = CreateRoot();
			var panel = new SaveDetailPanel(root);
			string raw = new UnityJsonSerializer().Serialize(new PresentationEnvelope
			{
				Value = payload, IsCrypted = false, LastWriteTime = 1
			});
			SaveRecord record = Record(raw);
			SaveEnvelopeParser.Apply(record);
			panel.SetRecord(record);

			Assert.That(panel.CurrentBuffer, Is.EqualTo(pretty));
			Assert.That(panel.IsDirty, Is.False);
			Assert.That(record.RawContent, Is.EqualTo(raw));
		}

		[Serializable]
		private sealed class PresentationEnvelope
		{
			public string Value;
			public bool IsCrypted;
			public long LastWriteTime;
		}

		[Test]
		public void Window_BuildLayoutLoadsStylesAndHasFullHeightStructure()
		{
			var root = new VisualElement();
			Assert.That(SaveExplorerWindow.BuildLayout(root), Is.True);
			VisualElement layout = root.Q("root");
			Assert.That(layout.styleSheets.count, Is.GreaterThan(0));
			Assert.That(layout.style.flexGrow.value, Is.EqualTo(1f));
			Assert.That(layout.Q("content").style.flexGrow.value, Is.EqualTo(1f));
			Assert.That(layout.Q("splitter").style.flexGrow.value, Is.EqualTo(1f));
			Assert.That(layout.Q("password-field").style.minWidth.value.value, Is.GreaterThanOrEqualTo(130f));
			Assert.That(layout.Q("detail-actions"), Is.Not.Null);
			Assert.That(layout.Q("list-count"), Is.Not.Null);
			Assert.That(SaveExplorerWindow.BuildLayout(root), Is.True);
			Assert.That(root.childCount, Is.EqualTo(1));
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
			Assert.That(panel.RestoreBuffer(1, "{\"Number\":3}", false, record.Provider.GetType().AssemblyQualifiedName), Is.True);

			Assert.That(panel.CurrentBuffer, Is.EqualTo("{\"Number\":3}"));
			Assert.That(panel.IsDirty, Is.True);
			Assert.That(root.Q<ToolbarButton>("btn-save").enabledSelf, Is.True);
		}

		private static VisualElement CreateRoot()
		{
			var root = new VisualElement();
			Assert.That(SaveExplorerWindow.BuildLayout(root), Is.True);
			return root;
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
