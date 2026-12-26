# DataPersistence

## Status
[![Unity Version](https://img.shields.io/badge/unity-6000.0+-000.svg)](https://unity3d.com/get-unity/download/archive)
![Tests](https://img.shields.io/badge/Tests-Passed-brightgreen.svg)

## Description
DataPersistence is a robust and flexible data saving and loading system for Unity, providing secure and efficient data storage with support for multiple storage backends, encryption, and serialization methods.

## Table of Contents
- [Getting Started](#getting-started)
    - [Prerequisites](#prerequisites)
    - [Manual Installation](#manual-installation)
    - [UPM Installation](#upm-installation)
- [Features](#features)
- [Basic Usage](#basic-usage)
- [Advanced Usage](#advanced-usage)
  - [Custom Storage Providers](#custom-storage-providers)
  - [Custom Cryptography](#custom-cryptography)
  - [Custom Serializers](#custom-serializers)
- [Editor Tools](#editor-tools)
- [API Reference](#api-reference)
  - [ISaveService](#isaveservice)
- [Testing](#testing)
- [License](#license)

## Getting Started
### Prerequisites
- [GIT](https://git-scm.com/downloads)
- [Unity](https://unity.com/releases/editor/archive) 6000.0+

### Manual Installation
1. Download the .unitypackage from the [releases](https://github.com/DanilChizhikov/DataPersistence/releases/) page.
2. Import com.dtech.data-persistence.x.x.x.unitypackage into your project.

### UPM Installation
1. Open the manifest.json file in your project's Packages folder.
2. Add the following line to the dependencies section:
    ```json
    "com.dtech.data-persistence": "https://github.com/DanilChizhikov/DataPersistence.git",
    ```
3. Unity will automatically import the package.

If you want to set a target version, DataPersistence uses the `v*.*.*` release tag so you can specify a version like #v1.0.0.

For example `https://github.com/DanilChizhikov/DataPersistence.git#v1.0.0`.

## Features
- 🔒 Secure data encryption (AES-256)
- 🗄️ Multiple storage providers (Binary, PlayerPrefs)
- 🔄 JSON serialization
- 🧪 Comprehensive test coverage
- ⚡ Asynchronous operations
- 🛡️ Type-safe data handling

## Basic Usage
```csharp
using DTech.DataPersistence;
using DTech.DataPersistence.Serializers;
using DTech.DataPersistence.StorageProviders.Binary;
using DTech.DataPersistence.Cryptographers.Aes;
using System.Threading.Tasks;
using UnityEngine;

public class GameManager : MonoBehaviour
{
    private ISaveService _saveService;

    private void Start()
    {
        // Initialize with default configuration
        var serializer = new UnityJsonSerializer();
        var storage = new FileStorageProvider(new FileProviderOptions(".save"));
        var crypto = new AesCryptographer(new AesConfig("your-secure-password"));
        
        _saveService = new SaveService(serializer, crypto, storage);
        
        // Save data
        SaveGameData();
    }

    private async void SaveGameData()
    {
        var gameData = new GameData
        {
            PlayerName = "Player1",
            Score = 1000,
            Level = 5
        };

        await _saveService.SaveAsync("save1", gameData);
        Debug.Log("Game saved successfully!");
    }

    private async Task<GameData> LoadGameData()
    {
        var defaultData = new GameData();
        return await _saveService.LoadAsync("save1", defaultData);
    }
}

[System.Serializable]
public class GameData
{
    public string PlayerName;
    public int Score;
    public int Level;
}
```

## Advanced Usage

### Custom Storage Providers
Implement `IStorageProvider`to create your own storage solution:
```csharp
public class CustomStorageProvider : IStorageProvider
{
    public bool ContainsKey(string key) { /* ... */ }
    public Task<bool> WriteAsync(string key, string value) { /* ... */ }
    public Task<StorageReadResponse> ReadAsync(string key, string defaultValue) { /* ... */ }
    public void Remove(string key) { /* ... */ }
}
```

### Custom Cryptography
Implement `ICryptographer`to create your own cryptography solution:
```csharp
public class CustomCryptographer : ICryptographer
{
    public string Encrypt(string data) { /* ... */ }
    public string Decrypt(string data) { /* ... */ }
}
```

### Custom Serializers

Implement the existing `ISerializer` interface and pass an instance directly to
`SaveService`. No attribute, registry, or editor dependency is required at runtime.
The same serializer handles both the payload and the package's save envelope, so
existing implementations continue to work without any changes to their stored format.

For example, the following deliberately simple custom format adds a marker and
encodes JSON as Base64. Base64 is not encryption.

```csharp
using System;
using System.Text;
using DTech.DataPersistence;
using UnityEngine;

public sealed class Base64Serializer : ISerializer
{
    public string Serialize(object value) => Encode(JsonUtility.ToJson(value));
    public T Deserialize<T>(string data) => JsonUtility.FromJson<T>(Decode(data));

    public static string Encode(string value) =>
        "save64:" + Convert.ToBase64String(Encoding.UTF8.GetBytes(value));

    public static string Decode(string value) =>
        Encoding.UTF8.GetString(Convert.FromBase64String(value.Substring(7)));
}
```

Create the service in the same way as before, substituting your serializer:

```csharp
ISaveService service = new SaveService(new Base64Serializer(), crypto, storage);
```

## Editor Tools

### Save Explorer
Open it from `Window > DTech > Data Persistence > Saves`.

- **File saves** are discovered by scanning `Application.persistentDataPath`. The key is the relative file name without its extension. The `Types` menu controls file extensions; `All Files` removes the filter.
- **PlayerPrefs** string values are enumerated on macOS and Windows editors. On Windows only the current editor hive is enumerated; standalone player data is not edited. Only file saves are listed on Linux editors.
- The built-in provider recognizes the standard `UnityJsonSerializer` envelope with the `Value`, `IsCrypted` and `LastWriteTime` fields.
- **Value** shows the payload through its matching inspector provider. Standard JSON objects and arrays are formatted for readability without modifying storage on view; edited JSON must be syntactically valid and is compacted without changing tokens. Encrypted saves use the provider's cryptographer and toolbar password.
- **Raw** shows the stored text. For known editable formats, raw edits must still match the same provider and deserialize as a valid envelope. Raw is an expert mode: payload contents are not validated.
- Before writing or deleting, the inspector verifies the current provider and the exact inspected (or explicitly confirmed overwrite) version. Changed saves must be refreshed before deletion; an overwrite confirmation cannot bypass format or subsequent change checks. File writes prepare and flush a temporary sibling before moving the original to a recovery path; the new file is published without replacing any concurrently recreated save. On failures the original is restored or retained if the original name is occupied. Deletion similarly verifies the quarantined file before marking it as a deleted backup. A preserved file is stored under a unique private sibling directory using its original filename. Successful file edits retain the previous version as a backup, and successful file deletions retain the deleted data. This avoids losing data written through an already open handle on runtimes that do not enforce file-sharing flags. After an interrupted operation, open Save Explorer before running the game and check **Recovery** or **Backups** in the footer. It discovers preserved files regardless of file type filters, shows both paths and whether the original is missing or occupied, and offers explicit restore only when the destination is free. A live recreation is never overwritten; reveal and compare both files manually when there is a conflict. Successful backups are labelled previous version or deleted save, with modified time and size. Backups accumulate until explicitly removed using **Remove backup**; no automatic deletion is performed. Stop writers and confirm the exact copy before removing it. If unsaved edits cannot be restored after a reload, they can be copied instead.
- Unknown formats are shown as **read-only Raw** with a message explaining how to add a `SaveInspectorProvider`. Binary or oversized files cannot be loaded by the text scanner. Custom storage outside the supported files and PlayerPrefs is not scanned automatically.

### Custom Save Inspector Providers

A runtime serializer never needs an editor provider to save or load data. To make
its format available for viewing and editing in Save Explorer, implement
`SaveInspectorProvider` in an Editor folder or Editor-only assembly. If using an
assembly definition, reference `com.dtech.data-persistence` and
`com.dtech.data-persistence.editor` as well as your serializer's assembly.

For the Base64 example above:

```csharp
using System;
using DTech.DataPersistence;
using DTech.DataPersistence.Editor;

public sealed class Base64SaveInspectorProvider : SaveInspectorProvider
{
    private readonly ISerializer _serializer = new Base64Serializer();

    public override ISerializer Serializer => _serializer;

    public override bool CanInspect(SaveInspectorContext context) =>
        context.RawContent.StartsWith("save64:", StringComparison.Ordinal);

    public override string FormatPayload(SaveInspectorContext context, string payload) =>
        Base64Serializer.Decode(payload);

    public override string ParsePayload(SaveInspectorContext context, string displayValue) =>
        Base64Serializer.Encode(displayValue);
}
```

The inspector discovers concrete providers automatically through Unity's TypeCache;
use a parameterless constructor. No runtime or manual registration is needed.
`CanInspect` must unambiguously identify your game's format using the raw content,
source, key, or location. A matching custom provider takes precedence over the
built-in provider; if multiple custom providers match, editing is disabled until
the predicates are made unambiguous.

Use the same serializer as your runtime save service. Override
`FormatPayload` and `ParsePayload` only when a reversible conversion is needed
to make the serialized payload readable. Override `CanEdit => false` if the
conversion is read-only. If the game uses a custom cryptographer, override
`CreateCryptographer(string password)` to return that implementation; the default
is the package's AES cryptographer. If a custom serializer uses the same outer
JSON fields as the built-in format, identify its saves explicitly in a provider
so the correct payload conversion and cryptography are used.

> The toolbar password is cached in `EditorPrefs` in plain text; use only development credentials.

> PlayerPrefs edits and deletion have no undo. File operations retain explicit backups; monitor backup storage and remove unneeded copies manually. File writes require filesystem support for atomic no-replace moves. The full replacement consists of separate moves, so stop gameplay or external writers while editing live saves. Unix staging begins with owner-only permissions; before replacing an existing save its mode, ACL and extended metadata are copied using the operating system's metadata-copy support. On Windows the original access rules, ownership and supported attributes are copied. If metadata preservation fails, the original is kept or recovered. Recovery directories are private. Read-only saves and symbolic links/junctions cannot be edited or deleted; linked directories are not scanned. Use
> the same encryption settings as the game. Save Explorer cannot infer a
> custom format or cryptographer from arbitrary stored text.

## API Reference

### ISaveService
- `Task SaveAsync<T>(string key, T value, bool isCrypted = true)` - Saves data with the specified key
- `Task<T> LoadAsync<T>(string key, T defaultValue)` - Loads data by key
- `bool HasSave(string key)` - Checks if data exists for the key
- `void Remove(string key)` - Removes data for the key

## Testing
The package includes tests for serializers, cryptography, storage, the save service and the Editor inspector.

To run the tests:
1. Open the Test Runner window (Window > General > Test Runner)
2. Select EditMode or PlayMode tests
3. Click "Run All"

## License
This project is licensed under the MIT License. See the [LICENSE](LICENSE) file for details.