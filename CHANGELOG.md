# Changelog

## [1.0.0] - unreleased

### Added
- ``Save Explorer`` editor window at ``Window/DTech/Data Persistence/Saves`` for listing, viewing and editing saves
- Enumeration of file saves in ``persistentDataPath`` and of PlayerPrefs on macOS and Windows editors
- ``Raw`` and ``Value`` inspection modes, with a password field cached in ``EditorPrefs``
- Editor-only ``SaveInspectorProvider`` extension point for custom serializers, payload conversion and cryptography; unsupported or ambiguous formats are read-only

### Fixed
- Keep previous file versions and deleted saves as explicit recoverable backups, validate before publication, and preserve modified timestamps and private staging ACLs
- Recover interrupted file edits from the Save Explorer recovery menu; reject linked or read-only paths and keep replacement files access-restricted
- Protect save writes and deletion against stale versions and failed file publication; verify Windows editor PlayerPrefs keys and bound external process scanning; reject invalid JSON in Value mode
- Prevent writing or deleting unrecognized save envelopes, changed providers or unverified PlayerPrefs keys
- Preserve unsaved value edits across reloads only when the provider still matches; offer to copy incompatible edits instead, and distinguish files with the same key
- Fix the Save Explorer layout, improve the search and password toolbar, save rows and empty states
- Pretty-print standard JSON values for inspection without modifying stored data on view
- Internal ``SaveEntity`` is now visible to ``com.dtech.data-persistence.editor``

## [0.1.1] - 2025-10-20

### Added
- Internal ``SaveEntity``

### Fixed
- Fixed issue with always save crypted value

## [0.1.0] - 2025-10-13

### Added
- Initial release