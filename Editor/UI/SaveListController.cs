using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace DTech.DataPersistence.Editor
{
	internal sealed class SaveListController
	{
		private const string RowClass = "dps-row";
		private const string StripeClass = "dps-row-stripe";
		private const string SourceClass = "dps-row-source";
		private const string KeyClass = "dps-row-key";
		private const string BadgeClass = "dps-row-badge";
		private const string TimeClass = "dps-row-time";
		private const string SizeClass = "dps-row-size";
		private const string SystemClass = "dps-row-system";

		private const string TimeFormat = "yyyy-MM-dd HH:mm";

		private static readonly Color _fileColor = new Color(0.36f, 0.58f, 0.85f);
		private static readonly Color _prefsColor = new Color(0.40f, 0.74f, 0.45f);
		private static readonly Color _errorColor = new Color(0.85f, 0.40f, 0.40f);

		private readonly ListView _list;
		private readonly VisualElement _emptyHint;
		private readonly List<SaveRecord> _all = new List<SaveRecord>();
		private readonly List<SaveRecord> _filtered = new List<SaveRecord>();

		private string _search = string.Empty;
		private SaveSource? _sourceFilter;
		private bool _suppressSelectionCallback;

		public Action<SaveRecord> OnSelected;

		/// <summary>
		/// Raised when a selection change is about to be applied. Returning false reverts it.
		/// </summary>
		public Func<bool> CanChangeSelection;

		public SaveRecord Selected { get; private set; }
		public int VisibleCount => _filtered.Count;
		public int TotalCount => _all.Count;

		public SaveListController(ListView list, VisualElement emptyHint)
		{
			_list = list;
			_emptyHint = emptyHint;

			_list.itemsSource = _filtered;
			_list.selectionType = SelectionType.Single;
			_list.showAlternatingRowBackgrounds = AlternatingRowBackground.ContentOnly;
			_list.makeItem = MakeRow;
			_list.bindItem = BindRow;
			_list.selectionChanged += SelectionChangedHandler;
		}

		public void SetRecords(IReadOnlyList<SaveRecord> records)
		{
			_all.Clear();
			if (records != null)
			{
				_all.AddRange(records);
			}

			RebuildFiltered();
		}

		public void SetSearch(string search)
		{
			_search = search ?? string.Empty;
			RebuildFiltered();
		}

		public void SetSourceFilter(SaveSource? source)
		{
			_sourceFilter = source;
			RebuildFiltered();
		}

		/// <summary>
		/// Selects a record by identity. Pass notify: false to keep the detail pane untouched,
		/// which is what preserves an unsaved buffer across a refresh.
		/// </summary>
		public bool TrySelect(SaveSource source, string key, string location, bool notify = true)
		{
			if (string.IsNullOrEmpty(key))
			{
				return false;
			}

			for (int i = 0; i < _filtered.Count; i++)
			{
				SaveRecord record = _filtered[i];
				if (record.Source == source && string.Equals(record.Key, key, StringComparison.Ordinal)
					&& string.Equals(record.Location, location, StringComparison.Ordinal))
				{
					_suppressSelectionCallback = true;
					_list.SetSelectionWithoutNotify(new[] { i });
					_suppressSelectionCallback = false;
					Selected = record;

					if (notify)
					{
						OnSelected?.Invoke(record);
					}

					return true;
				}
			}

			return false;
		}

		public void RestoreSelectionWithoutNotify()
		{
			int index = Selected != null ? _filtered.IndexOf(Selected) : -1;
			_suppressSelectionCallback = true;

			if (index >= 0)
			{
				_list.SetSelectionWithoutNotify(new[] { index });
			}
			else
			{
				_list.ClearSelection();
			}

			_suppressSelectionCallback = false;
		}

		private void RebuildFiltered()
		{
			_filtered.Clear();

			for (int i = 0; i < _all.Count; i++)
			{
				if (Passes(_all[i]))
				{
					_filtered.Add(_all[i]);
				}
			}

			_filtered.Sort(CompareRecords);
			_list.Rebuild();

			bool isEmpty = _filtered.Count == 0;
			_list.style.display = isEmpty ? DisplayStyle.None : DisplayStyle.Flex;
			_emptyHint.style.display = isEmpty ? DisplayStyle.Flex : DisplayStyle.None;
			if (isEmpty)
			{
				_emptyHint.Q<Label>("empty-title").text = _all.Count > 0 ? "No matching saves" : "No saves found";
				_emptyHint.Q<Label>("empty-description").text = _all.Count > 0
					? "Try a different search or source filter."
					: "Try refreshing or including other file types.";
			}

			RestoreSelectionWithoutNotify();
		}

		private static int CompareRecords(SaveRecord left, SaveRecord right)
		{
			if (left.Source != right.Source)
			{
				return left.Source.CompareTo(right.Source);
			}

			return string.Compare(left.Key, right.Key, StringComparison.OrdinalIgnoreCase);
		}

		private bool Passes(SaveRecord record)
		{
			if (_sourceFilter.HasValue && record.Source != _sourceFilter.Value)
			{
				return false;
			}

			if (string.IsNullOrEmpty(_search))
			{
				return true;
			}

			return Contains(record.Key, _search)
				|| Contains(record.Location, _search)
				|| Contains(record.RawContent, _search);
		}

		private static bool Contains(string value, string search)
		{
			return !string.IsNullOrEmpty(value)
				&& value.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0;
		}

		private static VisualElement MakeRow()
		{
			var row = new VisualElement();
			row.AddToClassList(RowClass);

			var stripe = new VisualElement();
			stripe.AddToClassList(StripeClass);
			row.Add(stripe);

			var body = new VisualElement();
			body.AddToClassList("dps-row-body");
			row.Add(body);

			var top = new VisualElement();
			top.AddToClassList("dps-row-line");
			body.Add(top);

			var key = new Label();
			key.AddToClassList(KeyClass);
			top.Add(key);

			var badge = new Label();
			badge.AddToClassList(BadgeClass);
			top.Add(badge);

			var meta = new VisualElement();
			meta.AddToClassList("dps-row-line");
			body.Add(meta);

			var source = new Label();
			source.AddToClassList(SourceClass);
			meta.Add(source);

			var time = new Label();
			time.AddToClassList(TimeClass);
			meta.Add(time);

			var size = new Label();
			size.AddToClassList(SizeClass);
			meta.Add(size);

			// Cached so BindRow never has to run a query.
			row.userData = new RowElements
			{
				Stripe = stripe,
				Source = source,
				Key = key,
				Badge = badge,
				Time = time,
				Size = size,
			};

			return row;
		}

		private void BindRow(VisualElement element, int index)
		{
			if (index < 0 || index >= _filtered.Count)
			{
				return;
			}

			if (!(element.userData is RowElements row))
			{
				return;
			}

			SaveRecord record = _filtered[index];

			row.Stripe.style.backgroundColor = GetStripeColor(record);
			row.Source.text = record.Source == SaveSource.File ? "FILE" : "PREF";
			int slash = record.Key.LastIndexOf('/');
			string folder = slash > 0 ? record.Key.Substring(0, slash) : string.Empty;
			row.Key.text = slash >= 0 ? record.Key.Substring(slash + 1) : record.Key;
			row.Key.tooltip = $"{record.Key}\n{record.ParseError ?? record.Location}";
			row.Badge.text = !record.HasEnvelope ? "RAW" : !record.CanEdit ? "RO" : record.IsCrypted ? "ENC" : string.Empty;

			DateTime timestamp = record.GetLastWriteDateTime();
			string time = timestamp == DateTime.MinValue ? "-" : timestamp.ToString(TimeFormat);
			row.Time.text = string.IsNullOrEmpty(folder) ? time : folder;
			row.Time.tooltip = string.IsNullOrEmpty(folder) ? time : $"{folder}\n{time}";
			row.Size.text = FormatSize(record.SizeBytes);

			element.EnableInClassList(SystemClass, record.IsSystemKey);
		}

		private static Color GetStripeColor(SaveRecord record)
		{
			if (!string.IsNullOrEmpty(record.ParseError))
			{
				return _errorColor;
			}

			return record.Source == SaveSource.File ? _fileColor : _prefsColor;
		}

		private static string FormatSize(long bytes)
		{
			if (bytes < 1024L)
			{
				return $"{bytes} B";
			}

			if (bytes < 1048576L)
			{
				return $"{bytes / 1024f:0.#} KB";
			}

			return $"{bytes / 1048576f:0.#} MB";
		}

		private void SelectionChangedHandler(IEnumerable<object> selection)
		{
			if (_suppressSelectionCallback)
			{
				return;
			}

			SaveRecord record = null;
			foreach (object item in selection)
			{
				record = item as SaveRecord;
				break;
			}

			if (record == Selected)
			{
				return;
			}

			if (CanChangeSelection != null && !CanChangeSelection.Invoke())
			{
				RestoreSelectionWithoutNotify();
				return;
			}

			Selected = record;
			OnSelected?.Invoke(record);
		}

		private sealed class RowElements
		{
			public VisualElement Stripe;
			public Label Source;
			public Label Key;
			public Label Badge;
			public Label Time;
			public Label Size;
		}
	}
}
