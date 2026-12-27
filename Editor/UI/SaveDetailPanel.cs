using System;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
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
		private readonly VisualElement _detailEmpty;
		private readonly VisualElement _detailHeader;
		private readonly VisualElement _detailActions;
		private readonly Label _detailLocation;
		private readonly Label _warningLabel;
		private static Font _editorFont;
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
		public bool CurrentEncrypt => _encryptToggle.value;

		private SaveRecord _record;
		private int _mode = RawMode;
		private string _baseline = string.Empty;
		private string _displayError;
		private bool _suppressTextCallback;
		private bool _baselineEncrypt;

		public SaveDetailPanel(VisualElement host)
		{
			_detailTitle = host.Q<Label>("detail-title");
			_detailMeta = host.Q<Label>("detail-meta");
			_detailEmpty = host.Q<VisualElement>("detail-empty");
			_detailHeader = host.Q<VisualElement>("detail-header");
			_detailActions = host.Q<VisualElement>("detail-actions");
			_detailLocation = host.Q<Label>("detail-location");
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
#if UNITY_2023_1_OR_NEWER
			_editorField.verticalScrollerVisibility = ScrollerVisibility.Auto;
#else
			_editorField.SetVerticalScrollerVisibility(ScrollerVisibility.Auto);
#endif
			if (_editorFont == null)
			{
				_editorFont = EditorGUIUtility.Load("Fonts/RobotoMono/RobotoMono-Regular.ttf") as Font;
			}

			if (_editorFont != null)
			{
				_editorField.style.unityFontDefinition = new StyleFontDefinition(_editorFont);
			}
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
			_displayError = null;
			IsDirty = false;

			bool hasRecord = record != null;
			_detailHeader.style.display = hasRecord ? DisplayStyle.Flex : DisplayStyle.None;
			_detailActions.style.display = hasRecord ? DisplayStyle.Flex : DisplayStyle.None;
			_detailToolbar.style.display = hasRecord ? DisplayStyle.Flex : DisplayStyle.None;
			_editorHost.style.display = hasRecord ? DisplayStyle.Flex : DisplayStyle.None;
			_detailEmpty.style.display = hasRecord ? DisplayStyle.None : DisplayStyle.Flex;

			if (!hasRecord)
			{
				_detailTitle.text = string.Empty;
				_detailMeta.text = string.Empty;
				_detailLocation.text = string.Empty;
				SetWarning(string.Empty);
				SetBuffer(string.Empty);
				return;
			}

			_encryptToggle.SetValueWithoutNotify(record.IsCrypted);
			_mode = CanUseValueMode() && (!record.IsCrypted || SavePasswordStore.HasPassword) ? ValueMode : RawMode;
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
		
		public bool RestoreBuffer(int mode, string buffer, bool encrypt, string providerIdentity)
		{
			if (_record == null || buffer == null || !_record.CanEdit ||
				!string.Equals(_record.Provider.GetType().AssemblyQualifiedName, providerIdentity, StringComparison.Ordinal) ||
				(mode == ValueMode && !CanUseValueMode()))
			{
				return false;
			}

			_mode = mode;
			ApplyMode();
			if (_mode != mode)
			{
				// A Value buffer must never be restored into Raw mode after a failed decode.
				return false;
			}

			_editorField.SetValueWithoutNotify(buffer);
			_encryptToggle.SetValueWithoutNotify(encrypt);
			UpdateDirty();
			return true;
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
			_baselineEncrypt = _record != null && _record.IsCrypted;
			_encryptToggle.SetValueWithoutNotify(_baselineEncrypt);
			IsDirty = false;
			_editorField.isReadOnly = _record == null || !_record.CanEdit;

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

			if (SaveEnvelopeParser.TryDecode(_record, SavePasswordStore.Password, out string plain, out string error))
			{
				_displayError = null;
				return plain;
			}

			_displayError = error;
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
			else if (!string.IsNullOrEmpty(_displayError))
			{
				_valueToggle.tooltip = $"Decryption failed: {_displayError}.";
			}
			else
			{
				_valueToggle.tooltip = "Show the payload inside the envelope, decrypted when possible.";
			}

			_encryptToggle.SetEnabled(_mode == ValueMode && _record != null && _record.CanEdit);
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
			_detailTitle.tooltip = _record.Key;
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
			string crypted = !_record.HasEnvelope ? "Unknown format" : _record.IsCrypted ? "Encrypted" : "Plain";
			string provider = _record.Provider?.GetType().Name ?? "No provider";
			_detailMeta.text = $"{crypted}  ·  {time}  ·  {provider}";
			_detailMeta.tooltip = _detailMeta.text;
			_detailLocation.text = _record.Location;
			_detailLocation.tooltip = _record.Location;
		}

		private void UpdateButtons()
		{
			bool canEdit = _record != null && _record.CanEdit;
			_revertButton.SetEnabled(canEdit && IsDirty);
			_deleteButton.SetEnabled(canEdit);
			_saveButton.SetEnabled(canEdit && IsDirty);
			_saveButton.tooltip = canEdit ? string.Empty :
				_record?.MutationError ?? "Read-only: this save requires a matching editable provider and a verified key.";
			_deleteButton.tooltip = _saveButton.tooltip;
		}

		private void UpdateWarning()
		{
			if (_record == null)
			{
				SetWarning(string.Empty);
				return;
			}

			if (!string.IsNullOrEmpty(_displayError))
			{
				SetWarning(_displayError);
				return;
			}

			if (!string.IsNullOrEmpty(_record.MutationError))
			{
				SetWarning(_record.MutationError);
				return;
			}

			if (!_record.ContentLoaded || !_record.HasEnvelope)
			{
				SetWarning((_record.ParseError ?? "Unsupported format.") + " Raw content is read-only.");
				return;
			}

			if (!_record.KeyVerified)
			{
				SetWarning("This PlayerPrefs key could not be verified. Editing and deletion are disabled.");
				return;
			}

			if (!_record.Provider.CanEdit)
			{
				SetWarning("The matching Save Inspector provider allows viewing only.");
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
					"Saving re-encrypts using the matching provider and toolbar password. Use the game's encryption settings.");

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

		private void UpdateDirty()
		{
			IsDirty = _record != null && _record.CanEdit &&
				(!string.Equals(_editorField.value, _baseline, StringComparison.Ordinal)
				|| (_mode == ValueMode && _encryptToggle.value != _baselineEncrypt));
			UpdateTitle();
			UpdateWarning();
			UpdateButtons();
		}

		private void EditorValueChangedHandler(ChangeEvent<string> evt)
		{
			if (!_suppressTextCallback)
			{
				UpdateDirty();
			}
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
			UpdateDirty();
		}

		private void SwitchMode(int mode)
		{
			if (_mode == mode || (mode == ValueMode && !CanUseValueMode()))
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
			_displayError = null;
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

			_editorField.SetValueWithoutNotify(_baseline);
			_encryptToggle.SetValueWithoutNotify(_baselineEncrypt);
			UpdateDirty();
		}

		private void SaveClickedHandler()
		{
			if (_record == null || !_record.CanEdit || !IsDirty)
			{
				return;
			}

			if (!SaveWriter.TryReadCurrent(_record, out string current, out string readError))
			{
				EditorUtility.DisplayDialog(Title, readError, "OK");
				return;
			}

			bool exists = current != null;
			if (!exists && !EditorUtility.DisplayDialog(Title,
					$"'{_record.Key}' no longer exists at {_record.Location}. Recreate it?", "Create", "Cancel"))
			{
				return;
			}

			bool changed = exists && !string.Equals(current, _record.RawContent, StringComparison.Ordinal);
			if (changed &&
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

			if (!SaveWriter.TryWrite(_record, content, out string writeError, allowRecreate: !exists, expectedCurrent: current))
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

			return SaveEnvelopeParser.TryBuild(_record, buffer, _encryptToggle.value, SavePasswordStore.Password,
				out content, out error);
		}

		private void DeleteClickedHandler()
		{
			if (_record == null || !_record.CanEdit)
			{
				return;
			}

			string consequence = _record.Source == SaveSource.File
				? "The file is removed from its original location but kept as a recoverable backup."
				: "This cannot be undone.";
			if (!EditorUtility.DisplayDialog(Title, $"Delete '{_record.Key}'?\n\n{_record.Location}\n\n{consequence}", "Delete", "Cancel"))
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