using System;
using System.Security.Cryptography;
using DTech.DataPersistence.Cryptographers.Aes;
using UnityEditor;

namespace DTech.DataPersistence.Editor
{
	internal static class SavePasswordStore
	{
		private const string PasswordKey = "DataPersistence.SaveExplorer.Password";
		private const string ShowPasswordKey = "DataPersistence.SaveExplorer.ShowPassword";
		
		private const int MinCipherLength = 24;
		
		public static string Password
		{
			get => EditorPrefs.GetString(PasswordKey, string.Empty);
			set => EditorPrefs.SetString(PasswordKey, value ?? string.Empty);
		}

		public static bool ShowPassword
		{
			get => EditorPrefs.GetBool(ShowPasswordKey, false);
			set => EditorPrefs.SetBool(ShowPasswordKey, value);
		}

		public static bool HasPassword => !string.IsNullOrEmpty(Password);

		private static string _cachedPassword;
		private static AesCryptographer _cachedCryptographer;

		public static bool TryDecrypt(string cipher, out string plain, out string error)
		{
			plain = null;

			if (string.IsNullOrEmpty(cipher))
			{
				error = "Nothing to decrypt.";
				return false;
			}

			if (cipher.Length < MinCipherLength)
			{
				error = "Payload is too short to be encrypted.";
				return false;
			}

			try
			{
				plain = GetCryptographer().Decrypt(cipher);
			}
			catch (Exception exception)
			{
				error = Describe(exception);
				return false;
			}

			error = null;
			return true;
		}

		public static bool TryEncrypt(string plain, out string cipher, out string error)
		{
			cipher = null;

			try
			{
				cipher = GetCryptographer().Encrypt(plain ?? string.Empty);
			}
			catch (Exception exception)
			{
				error = Describe(exception);
				return false;
			}

			error = null;
			return true;
		}

		private static AesCryptographer GetCryptographer()
		{
			string password = Password;
			if (_cachedCryptographer == null || !string.Equals(_cachedPassword, password, StringComparison.Ordinal))
			{
				_cachedPassword = password;
				_cachedCryptographer = new AesCryptographer(new AesConfig(password));
			}

			return _cachedCryptographer;
		}

		private static string Describe(Exception exception)
		{
			switch (exception)
			{
				case CryptographicException _:
					return "wrong password or corrupted payload";

				case FormatException _:
					return "payload is not valid base64";

				case ArgumentException _:
				case IndexOutOfRangeException _:
					return "payload is malformed";

				default:
					return exception.Message;
			}
		}
	}
}