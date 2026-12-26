# Changelog

## [1.0.0] - unreleased

### Added
- ``Save Explorer`` editor window at ``Window/DTech/Data Persistence/Saves`` for listing, viewing and editing saves
- Enumeration of file saves in ``persistentDataPath`` and of PlayerPrefs on macOS and Windows editors
- ``Raw`` and ``Value`` inspection modes, with a password field cached in ``EditorPrefs``
- Editor-only ``SaveInspectorProvider`` extension point for custom serializers, payload conversion and cryptography; unsupported or ambiguous formats are read-only

### Fixed
- Prevent writing unrecognized save envelopes or unverified PlayerPrefs keys
- Preserve unsaved value edits and distinguish files with the same key when refreshing or reloading
- Internal ``SaveEntity`` is now visible to ``com.dtech.data-persistence.editor``

## [0.1.1] - 2025-10-20

### Added
- Internal ``SaveEntity``

### Fixed
- Fixed issue with always save crypted value

## [0.1.0] - 2025-10-13

### Added
- Initial release