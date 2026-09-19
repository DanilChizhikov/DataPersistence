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
using System.Threading.Tasks;
using UnityEngine;

public class GameManager : MonoBehaviour
{
    private ISaveService _saveService;

    private void Start()
    {
        // Initialize with default configuration
        var serializer = new UnityJsonSerializer();
        var storage = new BinaryStorageProvider(new BinaryProviderOptions(".save"));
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
Implement `ISerializer`to create your own serialization solution:
```csharp
public class CustomSerializer : ISerializer
{
    public string Serialize(object obj) { /* ... */ }
    public T Deserialize<T>(string data) { /* ... */ }
}
```

## Editor Tools

### Save Explorer
Open it from `Window > DTech > Data Persistence > Saves`.

The window lists every save it can find and lets you inspect and edit it:

- **File saves** are discovered by scanning `Application.persistentDataPath`. The key is the file name without its extension. Which extensions are scanned is configurable through the `Types` menu, and `All Files` lifts the filter entirely.
- **PlayerPrefs** are enumerated on macOS and Windows editors. Linux editors are not supported — file saves are still listed, and the window says so in its footer.

Each save can be edited in one of two modes:

- **Raw** shows exactly what is stored, envelope and all. Saving writes the text back verbatim, so this mode always works — even for a corrupted save, an unknown password, or a file that was never written by this package.
- **Value** shows the payload inside the envelope, decrypted when the password is known. Saving rebuilds the envelope and refreshes its timestamp, optionally re-encrypting.

The `Password` field in the toolbar supplies the AES password used by `Value` mode.

> ⚠️ The password is cached in `EditorPrefs` **in plain text**. This is a convenience for development machines, not a secure store.

> ⚠️ Edits are written straight to disk or to PlayerPrefs, with no backup and no undo. Re-encrypting with a password that differs from the game's will make a save unreadable.

## API Reference

### ISaveService
- `Task SaveAsync<T>(string key, T value, bool isCrypted = true)` - Saves data with the specified key
- `Task<T> LoadAsync<T>(string key, T defaultValue)` - Loads data by key
- `bool HasSave(string key)` - Checks if data exists for the key
- `void Remove(string key)` - Removes data for the key

## Testing
The project includes a comprehensive set of unit tests that verify the correct operation of the object pool. All tests are passing successfully.

To run the tests:
1. Open the Test Runner window (Window > General > Test Runner)
2. Select PlayMode tests
3. Click "Run All"

## License
This project is licensed under the MIT License. See the [LICENSE](LICENSE) file for details.