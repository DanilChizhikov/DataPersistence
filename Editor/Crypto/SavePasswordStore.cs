using UnityEditor;

namespace DTech.DataPersistence.Editor
{
	internal static class SavePasswordStore
	{
		private const string PasswordKey = "DataPersistence.SaveExplorer.Password";
		private const string ShowPasswordKey = "DataPersistence.SaveExplorer.ShowPassword";
		
		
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

	}
}
