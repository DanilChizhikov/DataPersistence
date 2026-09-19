using System;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine.UIElements;

namespace DTech.DataPersistence.Editor
{
	internal sealed class SaveDetailPanel
	{
		public Action OnDataChanged;
		
		private const int RawMode = 0;
		private const int ValueMode = 1;

		private const string Title = "Save Explorer";
		private const string SelectedClass = "dps-mode-selected";
		private const string TimeFormat = "yyyy-MM-dd HH:mm:ss";

		private readonly Label _detailTitle;
		private readonly Label _detailMeta;
		private readonly Label _detailEmpty;
		private readonly Label _warningLabel;
		private readonly VisualElement _detailToolbar;
		private readonly VisualElement _editorHost;
		private readonly TextField _editorField;
		private readonly ToolbarToggle _rawToggle;
		private readonly ToolbarToggle _valueToggle;
		private readonly ToolbarToggle _encryptToggle;
		private readonly ToolbarButton _copyButton;
		private readonly ToolbarButton _revertButton;
		private readonly ToolbarButton _saveButton;
		private readonly ToolbarButton _deleteButton;
		
		public bool IsDirty { get; private set; }
		public SaveRecord Record => _record;
		public int CurrentMode => _mode;
		public string CurrentBuffer => _editorField.value;

		private SaveRecord _record;
		private int _mode = RawMode;
		private string _baseline = string.Empty;
		private string _decryptError;
		private bool _suppressTextCallback;

		public SaveDetailPanel(VisualElement host)
		{
			_detailTitle = host.Q<Label>("detail-title");
			_detailMeta = host.Q<Label>("detail-meta");
			_detailEmpty = host.Q<Label>("detail-empty");
			_warningLabel = host.Q<Label>("warning-label");
			_detailToolbar = host.Q<VisualElement>("detail-toolbar");
			_editorHost = host.Q<VisualElement>("editor-host");
			_editorField = host.Q<TextField>("editor-field");
			_rawToggle = host.Q<ToolbarToggle>("tgl-mode-raw");
			_valueToggle = host.Q<ToolbarToggle>("tgl-mode-value");
			_encryptToggle = host.Q<ToolbarToggle>("tgl-encrypt");
			_copyButton = host.Q<ToolbarButton>("btn-copy");
			_revertButton = host.Q<ToolbarButton>("btn-revert");
			_saveButton = host.Q<ToolbarButton>("btn-save");
			_deleteButton = host.Q<ToolbarButton>("btn-delete");

			_editorField.multiline = true;
			_editorField.RegisterValueChangedCallback(EditorValueChangedHandler);
			_rawToggle.RegisterValueChangedCallback(RawToggleChangedHandler);
			_valueToggle.RegisterValueChangedCallback(ValueToggleChangedHandler);
			_encryptToggle.RegisterValueChangedCallback(EncryptToggleChangedHandler);
			_copyButton.clicked += CopyClickedHandler;
			_revertButton.clicked += RevertClickedHandler;
			_saveButton.clicked += SaveClickedHandler;
			_deleteButton.clicked += DeleteClickedHandler;

			SetRecord(null);
		}

		public void SetRecord(SaveRecord record)
		{
			_record = record;
			_decryptError = null;
			IsDirty = false;

			bool hasRecord = record != null;
			_detailToolbar.style.display = hasRecord ? DisplayStyle.Flex : DisplayStyle.None;
			_editorHost.style.display = hasRecord ? DisplayStyle.Flex : DisplayStyle.None;
			_detailEmpty.style.display = hasRecord ? DisplayStyle.None : DisplayStyle.Flex;

			if (!hasRecord)
			{
				_detailTitle.text = string.Empty;
				_detailMeta.text = string.Empty;
				SetWarning(string.Empty);
				SetBuffer(string.Empty);
				return;
			}

			_encryptToggle.SetValueWithoutNotify(record.IsCrypted);
			_mode = RawMode;
			ApplyMode();
		}

		public void SetPassword()
		{
			if (_record == null)
			{
				return;
			}
			
			if (_mode == ValueMode && _record.IsCrypted && !IsDirty)
			{
				ApplyMode();
				return;
			}

			UpdateModeAvailability();
			UpdateWarning();
		}
		
		public void RestoreBuffer(int mode, string buffer)
		{
			if (_record == null || buffer == null)
			{
				return;
			}

			_mode = mode == ValueMode && CanUseValueMode() ? ValueMode : RawMode;
			ApplyMode();
			SetBuffer(buffer);
			IsDirty = !string.Equals(buffer, _baseline, StringComparison.Ordinal);
			UpdateTitle();
			UpdateWarning();
		}

		public bool ConfirmDiscardIfDirty()
		{
			if (!IsDirty || _record == null)
			{
				return true;
			}

			return EditorUtility.DisplayDialog(Title,
				$"Discard unsaved changes to '{_record.Key}'?", "Discard", "Cancel");
		}

		private void ApplyMode()
		{
			UpdateModeAvailability();

			_rawToggle.SetValueWithoutNotify(_mode == RawMode);
			_valueToggle.SetValueWithoutNotify(_mode == ValueMode);
			_rawToggle.EnableInClassList(SelectedClass, _mode == RawMode);
			_valueToggle.EnableInClassList(SelectedClass, _mode == ValueMode);

			SetBuffer(BuildBuffer());
			IsDirty = false;

			UpdateTitle();
			UpdateMeta();
			UpdateWarning();
			UpdateButtons();
		}

		private string BuildBuffer()
		{
			if (_record == null)
			{
				return string.Empty;
			}

			if (_mode == RawMode)
			{
				return _record.RawContent ?? string.Empty;
			}

			if (!_record.IsCrypted)
			{
				return _record.Envelope.Value ?? string.Empty;
			}

			if (SavePasswordStore.TryDecrypt(_record.Envelope.Value, out string plain, out string error))
			{
				_decryptError = null;
				return plain;
			}
			
			_decryptError = error;
			_mode = RawMode;
			_rawToggle.SetValueWithoutNotify(true);
			_valueToggle.SetValueWithoutNotify(false);
			_rawToggle.EnableInClassList(SelectedClass, true);
			_valueToggle.EnableInClassList(SelectedClass, false);
			UpdateModeAvailability();

			return _record.RawContent ?? string.Empty;
		}

		private bool CanUseValueMode()
		{
			return _record != null && _record.HasEnvelope && _record.ContentLoaded;
		}

		private void UpdateModeAvailability()
		{
			bool canUseValue = CanUseValueMode();
			_valueToggle.SetEnabled(canUseValue);

			if (!canUseValue)
			{
				_valueToggle.tooltip = _record != null && !string.IsNullOrEmpty(_record.ParseError)
					? _record.ParseError
					: "No save envelope to unwrap.";
			}
			else if (!string.IsNullOrEmpty(_decryptError))
			{
				_valueToggle.tooltip = $"Decryption failed: {_decryptError}.";
			}
			else
			{
				_valueToggle.tooltip = "Show the payload inside the envelope, decrypted when possible.";
			}

			_encryptToggle.SetEnabled(_mode == ValueMode);
		}

		private void UpdateTitle()
		{
			if (_record == null)
			{
				_detailTitle.text = string.Empty;
				return;
			}

			string prefix = IsDirty ? "*" : string.Empty;
			_detailTitle.text = $"{prefix}{_record.Key}";
		}

		private void UpdateMeta()
		{
			if (_record == null)
			{
				_detailMeta.text = string.Empty;
				return;
			}

			DateTime timestamp = _record.GetLastWriteDateTime();
			string time = timestamp == DateTime.MinValue ? "unknown" : timestamp.ToString(TimeFormat);
			string crypted = _record.IsCrypted ? "encrypted" : "plain";
			_detailMeta.text = $"{_record.Location}  ·  {crypted}  ·  {time}";
		}

		private void UpdateButtons()
		{
			bool hasRecord = _record != null;
			_revertButton.SetEnabled(hasRecord && IsDirty);
			_deleteButton.SetEnabled(hasRecord);
			
			bool canSave = hasRecord && _record.KeyVerified && _record.ContentLoaded;
			_saveButton.SetEnabled(canSave);
			_saveButton.tooltip = hasRecord && !_record.KeyVerified
				? "Registry key name could not be verified; editing would create a duplicate key."
				: string.Empty;
		}

		private void UpdateWarning()
		{
			if (_record == null)
			{
				SetWarning(string.Empty);
				return;
			}

			if (!string.IsNullOrEmpty(_decryptError))
			{
				SetWarning($"Decryption failed: {_decryptError}. Edit in Raw mode or fix the password.");
				return;
			}

			if (_record.IsCrypted && !SavePasswordStore.HasPassword)
			{
				SetWarning("Password is empty.");
				return;
			}

			if (_mode == ValueMode && _encryptToggle.value)
			{
				SetWarning(
					"Saving re-encrypts with the toolbar password. If it differs from the game's password, this save becomes unreadable.");

				return;
			}

			if (_mode == RawMode && !_record.HasEnvelope && _record.ContentLoaded &&
				SaveEnvelopeParser.LooksLikeJsonObject(_editorField.value))
			{
				SetWarning(
					"Not a SaveEntity envelope (expects Value / IsCrypted / LastWriteTime). The game will fail to load this key.");

				return;
			}

			if (!_record.ContentLoaded && !string.IsNullOrEmpty(_record.ParseError))
			{
				SetWarning(_record.ParseError);
				return;
			}

			SetWarning(IsDirty ? "Unsaved changes." : string.Empty);
		}

		private void SetWarning(string message)
		{
			_warningLabel.text = message ?? string.Empty;
			_warningLabel.style.display = string.IsNullOrEmpty(message) ? DisplayStyle.None : DisplayStyle.Flex;
		}

		private void SetBuffer(string value)
		{
			_baseline = value ?? string.Empty;
			_suppressTextCallback = true;
			_editorField.SetValueWithoutNotify(_baseline);
			_suppressTextCallback = false;
		}

		private void EditorValueChangedHandler(ChangeEvent<string> evt)
		{
			if (_suppressTextCallback || _record == null)
			{
				return;
			}

			IsDirty = !string.Equals(evt.newValue, _baseline, StringComparison.Ordinal);
			UpdateTitle();
			UpdateWarning();
			UpdateButtons();
		}

		private void RawToggleChangedHandler(ChangeEvent<bool> evt)
		{
			if (!evt.newValue)
			{
				_rawToggle.SetValueWithoutNotify(_mode == RawMode);
				return;
			}

			SwitchMode(RawMode);
		}

		private void ValueToggleChangedHandler(ChangeEvent<bool> evt)
		{
			if (!evt.newValue)
			{
				_valueToggle.SetValueWithoutNotify(_mode == ValueMode);
				return;
			}

			SwitchMode(ValueMode);
		}

		private void EncryptToggleChangedHandler(ChangeEvent<bool> evt)
		{
			if (_mode == ValueMode && _record != null)
			{
				IsDirty = true;
				UpdateTitle();
				UpdateButtons();
			}

			UpdateWarning();
		}

		private void SwitchMode(int mode)
		{
			if (_mode == mode)
			{
				return;
			}

			if (!ConfirmDiscardIfDirty())
			{
				_rawToggle.SetValueWithoutNotify(_mode == RawMode);
				_valueToggle.SetValueWithoutNotify(_mode == ValueMode);
				return;
			}

			_mode = mode;
			_decryptError = null;
			ApplyMode();
		}

		private void CopyClickedHandler()
		{
			EditorGUIUtility.systemCopyBuffer = _editorField.value ?? string.Empty;
		}

		private void RevertClickedHandler()
		{
			if (!ConfirmDiscardIfDirty())
			{
				return;
			}

			SetBuffer(_baseline);
			IsDirty = false;
			UpdateTitle();
			UpdateWarning();
			UpdateButtons();
		}

		private void SaveClickedHandler()
		{
			if (_record == null)
			{
				return;
			}

			if (!SaveWriter.Exists(_record) && !EditorUtility.DisplayDialog(Title,
					$"'{_record.Key}' no longer exists at {_record.Location}. Recreate it?", "Create", "Cancel"))
			{
				return;
			}

			if (SaveWriter.Exists(_record) && SaveWriter.HasChangedOnDisk(_record) &&
				!EditorUtility.DisplayDialog(Title,
					$"'{_record.Key}' changed since it was loaded. Overwrite?", "Overwrite", "Cancel"))
			{
				return;
			}

			if (!TryBuildContent(out string content, out string buildError))
			{
				EditorUtility.DisplayDialog(Title, buildError, "OK");
				return;
			}

			if (!SaveWriter.TryWrite(_record, content, out string writeError))
			{
				EditorUtility.DisplayDialog(Title, $"Failed to save '{_record.Key}':\n{writeError}", "OK");
				return;
			}

			IsDirty = false;
			ApplyMode();
			OnDataChanged?.Invoke();
		}

		private bool TryBuildContent(out string content, out string error)
		{
			string buffer = _editorField.value ?? string.Empty;

			if (_mode == RawMode)
			{
				content = buffer;
				error = null;
				return true;
			}

			bool encrypt = _encryptToggle.value;
			string payload = buffer;

			if (encrypt && !SavePasswordStore.TryEncrypt(buffer, out payload, out string encryptError))
			{
				content = null;
				error = $"Failed to encrypt: {encryptError}.";
				return false;
			}
			
			content = SaveEnvelopeParser.BuildEnvelope(payload, encrypt, DateTime.Now.Ticks);
			error = null;
			return true;
		}

		private void DeleteClickedHandler()
		{
			if (_record == null)
			{
				return;
			}

			if (!EditorUtility.DisplayDialog(Title, $"Delete '{_record.Key}'?\n\n{_record.Location}\n\nThis cannot be undone.", "Delete", "Cancel"))
			{
				return;
			}

			if (!SaveWriter.TryDelete(_record, out string error))
			{
				EditorUtility.DisplayDialog(Title, $"Failed to delete '{_record.Key}':\n{error}", "OK");
				return;
			}

			IsDirty = false;
			SetRecord(null);
			OnDataChanged?.Invoke();
		}
	}
}