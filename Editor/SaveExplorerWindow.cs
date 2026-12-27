using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace DTech.DataPersistence.Editor
{
	internal sealed class SaveExplorerWindow : EditorWindow
	{
		private const string Title = "Save Explorer";
		private const string MenuPath = "Window/DTech/Data Persistence/Saves";
		private const string UxmlGuid = "f2f1e0799642948e7a6555006aaf078b";
		private const string UssGuid = "4c510ff8bd781448bae000e9d03c5366";
		private const string LogPrefix = "[DataPersistence]";
		private const string SplitPxKey = "DataPersistence.SaveExplorer.SplitPx";
		private const string SourceFilterKey = "DataPersistence.SaveExplorer.SourceFilter";
		private const string ShowSystemKey = "DataPersistence.SaveExplorer.ShowSystemKeys";
		private const string ExtensionsKey = "DataPersistence.SaveExplorer.Extensions";
		private const string AllExtensionsKey = "DataPersistence.SaveExplorer.AllExtensions";
		private const string DefaultExtensions = "bin,save,json,dat";
		
		private const float DefaultSplitWidth = 320f;
		private const float MinSplitWidth = 280f;
		private const float MinDetailWidth = 330f;
		
		private const int SourceFilterAll = 0;
		private const int SourceFilterFile = 1;
		private const int SourceFilterPrefs = 2;
		
		private static readonly string[] _knownExtensions = { "bin", "save", "json", "dat", "txt" };
		
		private readonly List<string> _extensions = new List<string>();

		[SerializeField] private string _pendingKey;
		[SerializeField] private string _pendingBuffer;
		[SerializeField] private int _pendingSource;
		[SerializeField] private int _pendingMode;
		[SerializeField] private bool _hasPendingBuffer;
		[SerializeField] private bool _pendingEncrypt;
		[SerializeField] private string _pendingRawSnapshot;
		[SerializeField] private string _pendingLocation;
		[SerializeField] private string _pendingProviderIdentity;

		private TwoPaneSplitView _splitter;
		private ListView _list;
		private VisualElement _emptyHint;
		private Label _listCount;
		private Label _footerLabel;
		private Label _noticeLabel;
		private TextField _passwordField;
		private ToolbarToggle _showPasswordToggle;
		private ToolbarToggle _systemToggle;
		private ToolbarSearchField _searchField;
		private ToolbarMenu _sourceMenu;
		private ToolbarMenu _extMenu;
		private ToolbarMenu _recoveryMenu;
		private SaveListController _listController;
		private SaveDetailPanel _detailPanel;
		private int _sourceFilter = SourceFilterAll;
		private bool _showSystemKeys;
		private bool _allExtensions;
		private string _notice = string.Empty;

		[MenuItem(MenuPath)]
		public static void Open()
		{
			SaveExplorerWindow window = GetWindow<SaveExplorerWindow>();
			window.titleContent = new GUIContent(Title);
			window.minSize = new Vector2(720f, 480f);
			window.Show();
		}

		private void OnEnable()
		{
			EditorApplication.playModeStateChanged += PlayModeStateChangedHandler;
		}

		private void OnDisable()
		{
			EditorApplication.playModeStateChanged -= PlayModeStateChangedHandler;
			CapturePendingState();
		}

		private void OnFocus()
		{
			if (_listController == null)
			{
				return;
			}
			
			Refresh(false);
		}

		public void CreateGUI()
		{
			if (_detailPanel != null)
			{
				CapturePendingState();
			}

			VisualElement root = rootVisualElement;
			if (!BuildLayout(root))
			{
				_listController = null;
				_detailPanel = null;
				return;
			}

			CacheElements(root);
			LoadPreferences();
			BuildControllers();
			BindToolbar();
			InitSplitter();
			Refresh();
			RestorePendingState();
		}

		internal static bool BuildLayout(VisualElement root)
		{
			root.Clear();
			root.style.flexGrow = 1;
			root.style.flexDirection = FlexDirection.Column;
			root.style.minHeight = 0;

			// GUIDs resolve both an Assets installation and a UPM package. Resources with
			// the same name cannot silently supply the wrong stylesheet.
			var tree = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(AssetDatabase.GUIDToAssetPath(UxmlGuid));
			var styles = AssetDatabase.LoadAssetAtPath<StyleSheet>(AssetDatabase.GUIDToAssetPath(UssGuid));
			if (tree == null || styles == null)
			{
				root.Add(new HelpBox("Save Explorer UI assets are missing. Reimport DataPersistence.", HelpBoxMessageType.Error));
				return false;
			}

			tree.CloneTree(root);
			VisualElement layout = root.Q<VisualElement>("root");
			if (layout == null)
			{
				root.Clear();
				root.Add(new HelpBox("Save Explorer layout is invalid. Reimport DataPersistence.", HelpBoxMessageType.Error));
				return false;
			}

			layout.styleSheets.Add(styles);
			layout.AddToClassList(EditorGUIUtility.isProSkin ? "dps-dark" : "dps-light");
			// Keep the structural flex dimensions explicit even if the editor's
			// template/container style defaults change.
			layout.style.flexGrow = 1;
			layout.style.minHeight = 0;
			layout.Q("content").style.flexGrow = 1;
			layout.Q("content").style.minHeight = 0;
			layout.Q("splitter").style.flexGrow = 1;
			layout.Q("splitter").style.minHeight = 0;
			layout.Q("password-field").style.minWidth = 130;
			layout.Q("footer").style.flexShrink = 0;
			return true;
		}

		private void CacheElements(VisualElement root)
		{
			_splitter = root.Q<TwoPaneSplitView>("splitter");
			_list = root.Q<ListView>("list");
			_emptyHint = root.Q<VisualElement>("empty-hint");
			_listCount = root.Q<Label>("list-count");
			_footerLabel = root.Q<Label>("footer-label");
			_noticeLabel = root.Q<Label>("notice-label");
			_passwordField = root.Q<TextField>("password-field");
			_showPasswordToggle = root.Q<ToolbarToggle>("tgl-show-password");
			_systemToggle = root.Q<ToolbarToggle>("tgl-system");
			_searchField = root.Q<ToolbarSearchField>("search-field");
			_sourceMenu = root.Q<ToolbarMenu>("source-menu");
			_extMenu = root.Q<ToolbarMenu>("ext-menu");
			_recoveryMenu = root.Q<ToolbarMenu>("recovery-menu");
		}

		private void LoadPreferences()
		{
			_sourceFilter = EditorPrefs.GetInt(SourceFilterKey, SourceFilterAll);
			_showSystemKeys = EditorPrefs.GetBool(ShowSystemKey, false);
			_allExtensions = EditorPrefs.GetBool(AllExtensionsKey, false);

			_extensions.Clear();
			string raw = EditorPrefs.GetString(ExtensionsKey, DefaultExtensions);
			string[] parts = raw.Split(',');
			for (int i = 0; i < parts.Length; i++)
			{
				string extension = parts[i].Trim().TrimStart('.');
				if (!string.IsNullOrEmpty(extension))
				{
					_extensions.Add(extension);
				}
			}
		}

		private void BuildControllers()
		{
			_listController = new SaveListController(_list, _emptyHint);
			_detailPanel = new SaveDetailPanel(rootVisualElement);

			_listController.OnSelected = SelectionChangedHandler;
			_listController.CanChangeSelection = () => _detailPanel.ConfirmDiscardIfDirty();
			_detailPanel.OnDataChanged += () => Refresh();
		}

		private void BindToolbar()
		{
			rootVisualElement.Q<ToolbarButton>("btn-refresh").clicked += RefreshClickedHandler;
			rootVisualElement.Q<ToolbarButton>("btn-reveal").clicked += RevealClickedHandler;
			
			_passwordField.isPasswordField = !SavePasswordStore.ShowPassword;
			_passwordField.SetValueWithoutNotify(SavePasswordStore.Password);
			_passwordField.RegisterValueChangedCallback(PasswordChangedHandler);

			_showPasswordToggle.SetValueWithoutNotify(SavePasswordStore.ShowPassword);
			_showPasswordToggle.RegisterValueChangedCallback(ShowPasswordChangedHandler);

			_systemToggle.SetValueWithoutNotify(_showSystemKeys);
			_systemToggle.RegisterValueChangedCallback(SystemToggleChangedHandler);

			_searchField.RegisterValueChangedCallback(SearchChangedHandler);

			RebuildSourceMenu();
			RebuildExtensionsMenu();
			ApplySourceFilter();
		}

		private void RebuildSourceMenu()
		{
			_sourceMenu.menu.ClearItems();
			AddSourceItem("All", SourceFilterAll);
			AddSourceItem("Files", SourceFilterFile);
			AddSourceItem("PlayerPrefs", SourceFilterPrefs);
			_sourceMenu.text = GetSourceLabel(_sourceFilter);
		}

		private void AddSourceItem(string label, int filter)
		{
			_sourceMenu.menu.AppendAction(label,
				_ => SetSourceFilter(filter),
				_ => _sourceFilter == filter ? DropdownMenuAction.Status.Checked : DropdownMenuAction.Status.Normal);
		}

		private static string GetSourceLabel(int filter)
		{
			switch (filter)
			{
				case SourceFilterFile:
					return "Files";

				case SourceFilterPrefs:
					return "PlayerPrefs";

				default:
					return "All";
			}
		}

		private void SetSourceFilter(int filter)
		{
			_sourceFilter = filter;
			EditorPrefs.SetInt(SourceFilterKey, filter);
			_sourceMenu.text = GetSourceLabel(filter);
			ApplySourceFilter();
			UpdateFooter();
		}

		private void ApplySourceFilter()
		{
			switch (_sourceFilter)
			{
				case SourceFilterFile:
					_listController.SetSourceFilter(SaveSource.File);
					break;

				case SourceFilterPrefs:
					_listController.SetSourceFilter(SaveSource.PlayerPrefs);
					break;

				default:
					_listController.SetSourceFilter(null);
					break;
			}
		}

		private void RebuildExtensionsMenu()
		{
			_extMenu.menu.ClearItems();
			_extMenu.menu.AppendAction("All Files",
				_ => SetAllExtensions(!_allExtensions),
				_ => _allExtensions ? DropdownMenuAction.Status.Checked : DropdownMenuAction.Status.Normal);

			_extMenu.menu.AppendSeparator();

			for (int i = 0; i < _knownExtensions.Length; i++)
			{
				string extension = _knownExtensions[i];
				_extMenu.menu.AppendAction($".{extension}",
					_ => ToggleExtension(extension),
					_ => GetExtensionStatus(extension));
			}

			_extMenu.text = _allExtensions ? "All Files" : "Types";
		}

		private DropdownMenuAction.Status GetExtensionStatus(string extension)
		{
			if (_allExtensions)
			{
				return DropdownMenuAction.Status.Disabled;
			}

			return _extensions.Contains(extension)
				? DropdownMenuAction.Status.Checked
				: DropdownMenuAction.Status.Normal;
		}

		private void ToggleExtension(string extension)
		{
			if (!_extensions.Remove(extension))
			{
				_extensions.Add(extension);
			}

			EditorPrefs.SetString(ExtensionsKey, string.Join(",", _extensions));
			RebuildExtensionsMenu();
			Refresh();
		}

		private void SetAllExtensions(bool value)
		{
			_allExtensions = value;
			EditorPrefs.SetBool(AllExtensionsKey, value);
			RebuildExtensionsMenu();
			Refresh();
		}

		private void InitSplitter()
		{
			float saved = EditorPrefs.GetFloat(SplitPxKey, DefaultSplitWidth);
			_splitter.fixedPaneInitialDimension = Mathf.Clamp(saved, MinSplitWidth, Mathf.Max(MinSplitWidth, position.width - MinDetailWidth));

			VisualElement listHost = rootVisualElement.Q<VisualElement>("list-host");
			listHost.RegisterCallback<GeometryChangedEvent>(ListGeometryChangedHandler);
		}

		private void ListGeometryChangedHandler(GeometryChangedEvent evt)
		{
			float width = evt.newRect.width;
			if (width < MinSplitWidth)
			{
				return;
			}

			EditorPrefs.SetFloat(SplitPxKey, width);
		}

		private void Refresh(bool showProgress = true)
		{
			var result = new SaveScanResult();

			try
			{
				if (showProgress)
				{
					EditorUtility.DisplayProgressBar(Title, "Scanning saves...", 0.5f);
				}

				FileSaveScanner.Scan(result, _extensions, _allExtensions);
				PlayerPrefsScanner.Scan(result, _showSystemKeys);
			}
			finally
			{
				if (showProgress)
				{
					EditorUtility.ClearProgressBar();
				}
			}

			// An unsaved buffer must survive a refresh, so the detail pane is only re-bound when it is clean.
			bool preserveDetail = _detailPanel.IsDirty;
			SaveRecord previous = _listController.Selected;
			_listController.SetRecords(result.Records);

			if (previous != null)
			{
				bool found = _listController.TrySelect(previous.Source, previous.Key, previous.Location, !preserveDetail);
				if (!found && !preserveDetail)
				{
					_detailPanel.SetRecord(null);
				}
			}

			RebuildRecoveryMenu(result.Recoveries);

			_notice = result.Notices.Count > 0 ? string.Join("  ·  ", result.Notices) : string.Empty;
			_noticeLabel.text = _notice;
			_noticeLabel.tooltip = _notice;

			UpdateFooter();
		}

		private void RebuildRecoveryMenu(List<SaveRecovery> recoveries)
		{
			_recoveryMenu.menu.ClearItems();
			_recoveryMenu.style.display = recoveries.Count > 0 ? DisplayStyle.Flex : DisplayStyle.None;
			bool interrupted = recoveries.Exists(recovery => recovery.Kind == SaveRecoveryKind.Interrupted);
			_recoveryMenu.text = $"{(interrupted ? "Recovery" : "Backups")} ({recoveries.Count})";
			recoveries.Sort((first, second) => string.CompareOrdinal(first.OriginalPath, second.OriginalPath));

			var tooltip = new StringBuilder("Previous save versions and interrupted operations. No backups are removed or restored automatically.");
			for (int i = 0; i < recoveries.Count; i++)
			{
				SaveRecovery recovery = recoveries[i];
				string state = RecoveryState(recovery);
				string section = $"{i + 1}. {Path.GetFileName(recovery.OriginalPath)} ({state})";
				tooltip.Append("\n\n").Append(DescribeRecovery(recovery));
				_recoveryMenu.menu.AppendAction(section + "/Show paths", _ =>
					EditorUtility.DisplayDialog("Save Recovery", DescribeRecovery(recovery), "OK"));
				_recoveryMenu.menu.AppendAction(section + "/Restore original", _ => RestoreRecovery(recovery),
					_ => recovery.OriginalExists ? DropdownMenuAction.Status.Disabled : DropdownMenuAction.Status.Normal);
				_recoveryMenu.menu.AppendAction(section + "/Reveal recovery file", _ =>
					EditorUtility.RevealInFinder(recovery.RecoveryPath));
				_recoveryMenu.menu.AppendAction(section + "/Reveal original location", _ =>
					EditorUtility.RevealInFinder(recovery.OriginalExists ? recovery.OriginalPath : Path.GetDirectoryName(recovery.OriginalPath)));
				_recoveryMenu.menu.AppendAction(section + "/Remove backup", _ => RemoveBackup(recovery),
					_ => recovery.Kind == SaveRecoveryKind.Interrupted ? DropdownMenuAction.Status.Disabled :
						DropdownMenuAction.Status.Normal);
			}

			_recoveryMenu.tooltip = tooltip.ToString();
		}

		private static string RecoveryState(SaveRecovery recovery)
		{
			switch (recovery.Kind)
			{
				case SaveRecoveryKind.EditedBackup: return "previous version";
				case SaveRecoveryKind.DeletedBackup: return "deleted save";
				default: return recovery.OriginalExists ? "conflict" : "interrupted";
			}
		}

		private static string DescribeRecovery(SaveRecovery recovery)
		{
			string state = RecoveryState(recovery);
			string destination = recovery.OriginalExists
				? "The original path is occupied. Both files are preserved; compare them manually."
				: "The original is missing. Stop live writers before restoring the preserved file.";
			string details = recovery.TryGetInfo(out long size, out DateTime modifiedUtc)
				? $"\nModified: {modifiedUtc.ToLocalTime():g}  ·  {size} bytes" : string.Empty;
			return $"{state}: {destination}\n\nOriginal: {recovery.OriginalPath}\n\nPreserved: {recovery.RecoveryPath}{details}";
		}

		private void RemoveBackup(SaveRecovery recovery)
		{
			if (!recovery.TryGetInfo(out long size, out DateTime modifiedUtc))
			{
				EditorUtility.DisplayDialog("Save Backup", "The backup is no longer available. Refresh the inspector.", "OK");
				Refresh();
				return;
			}

			if (!EditorUtility.DisplayDialog("Remove Save Backup",
				$"Permanently remove this preserved file? The original path is not modified. " +
				$"Stop live writers first. If this is the only remaining copy, its data will be lost.\n\n{DescribeRecovery(recovery)}",
				"Remove backup", "Cancel"))
			{
				return;
			}

			if (!recovery.TryRemoveBackup(size, modifiedUtc, out string error))
			{
				EditorUtility.DisplayDialog("Save Backup", error, "OK");
			}

			Refresh();
		}

		private void RestoreRecovery(SaveRecovery recovery)
		{
			if (recovery.OriginalExists)
			{
				EditorUtility.DisplayDialog("Save Recovery", DescribeRecovery(recovery), "OK");
				Refresh();
				return;
			}

			if (!EditorUtility.DisplayDialog("Save Recovery", DescribeRecovery(recovery), "Restore", "Cancel"))
			{
				return;
			}

			if (!recovery.TryRestore(out string error))
			{
				EditorUtility.DisplayDialog("Save Recovery", $"{error}\n\n{DescribeRecovery(recovery)}", "OK");
			}

			Refresh();
		}

		private void UpdateFooter()
		{
			_footerLabel.text =
				$"{_listController.VisibleCount} / {_listController.TotalCount} saves  ·  {FileSaveScanner.RootPath}";

			_footerLabel.tooltip = FileSaveScanner.RootPath;
			_listCount.text = $"{_listController.VisibleCount} / {_listController.TotalCount}";
			_footerLabel.EnableInClassList("dps-footer-dirty", _detailPanel != null && _detailPanel.IsDirty);
		}

		private void RestorePendingState()
		{
			if (string.IsNullOrEmpty(_pendingKey))
			{
				return;
			}

			var source = (SaveSource)_pendingSource;
			bool selected = _listController.TrySelect(source, _pendingKey, _pendingLocation);
			if (_hasPendingBuffer)
			{
				SaveRecord record = _detailPanel.Record;
				if (!selected || record == null || !record.CanEdit ||
					!string.Equals(record.Provider?.GetType().AssemblyQualifiedName, _pendingProviderIdentity, StringComparison.Ordinal))
				{
					OfferPendingCopy("This save is unavailable or now uses a different provider. Its unsaved edits cannot be restored safely.");
				}
				else
				{
					bool restore = record.RawContent == _pendingRawSnapshot;
					if (!restore)
					{
						int choice = EditorUtility.DisplayDialogComplex(Title,
							"This save changed while the inspector was reloading. Restore your unsaved edits?",
							"Restore", "Copy edits", "Discard");
						restore = choice == 0;
						if (choice == 1)
						{
							EditorGUIUtility.systemCopyBuffer = _pendingBuffer;
						}
					}

					if (restore && !_detailPanel.RestoreBuffer(_pendingMode, _pendingBuffer, _pendingEncrypt, _pendingProviderIdentity))
					{
						OfferPendingCopy("The original display mode is no longer available. Your unsaved edits cannot be restored safely.");
					}
				}
			}

			_pendingKey = null;
			_pendingBuffer = null;
			_pendingRawSnapshot = null;
			_pendingLocation = null;
			_pendingProviderIdentity = null;
			_hasPendingBuffer = false;
		}

		private void OfferPendingCopy(string message)
		{
			if (EditorUtility.DisplayDialog(Title, message, "Copy edits", "Discard"))
			{
				EditorGUIUtility.systemCopyBuffer = _pendingBuffer;
			}
		}

		private void CapturePendingState()
		{
			if (_detailPanel?.Record == null)
			{
				return;
			}

			_pendingKey = _detailPanel.Record.Key;
			_pendingLocation = _detailPanel.Record.Location;
			_pendingSource = (int)_detailPanel.Record.Source;
			_pendingMode = _detailPanel.CurrentMode;
			_hasPendingBuffer = _detailPanel.IsDirty;
			_pendingEncrypt = _detailPanel.CurrentEncrypt;
			_pendingBuffer = _hasPendingBuffer ? _detailPanel.CurrentBuffer : null;
			_pendingRawSnapshot = _hasPendingBuffer ? _detailPanel.Record.RawContent : null;
			_pendingProviderIdentity = _hasPendingBuffer ? _detailPanel.Record.Provider?.GetType().AssemblyQualifiedName : null;
		}

		private void SelectionChangedHandler(SaveRecord record)
		{
			_detailPanel.SetRecord(record);
			UpdateFooter();
		}

		private void RefreshClickedHandler()
		{
			Refresh();
		}

		private void RevealClickedHandler()
		{
			SaveWriter.Reveal(_listController.Selected);
		}

		private void PasswordChangedHandler(ChangeEvent<string> evt)
		{
			SavePasswordStore.Password = evt.newValue;
			_detailPanel.SetPassword();
		}

		private void ShowPasswordChangedHandler(ChangeEvent<bool> evt)
		{
			SavePasswordStore.ShowPassword = evt.newValue;
			_passwordField.isPasswordField = !evt.newValue;
		}

		private void SystemToggleChangedHandler(ChangeEvent<bool> evt)
		{
			_showSystemKeys = evt.newValue;
			EditorPrefs.SetBool(ShowSystemKey, _showSystemKeys);
			Refresh();
		}

		private void SearchChangedHandler(ChangeEvent<string> evt)
		{
			_listController.SetSearch(evt.newValue);
			UpdateFooter();
		}

		private void PlayModeStateChangedHandler(PlayModeStateChange change)
		{
			if (_listController == null)
			{
				return;
			}

			switch (change)
			{
				case PlayModeStateChange.EnteredEditMode:
					Refresh();
					break;

				case PlayModeStateChange.ExitingEditMode:
					CapturePendingState();
					if (_detailPanel.IsDirty)
					{
						Debug.Log($"{LogPrefix} Play mode may overwrite the save you are editing.");
					}

					break;
			}
		}
	}
}