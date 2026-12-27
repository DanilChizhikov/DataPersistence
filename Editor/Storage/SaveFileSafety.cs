using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using UnityEngine;

namespace DTech.DataPersistence.Editor
{
	internal static class SaveFileSafety
	{
		public static void EnsurePath(string root, string path, bool allowMissing, bool requireWritable)
		{
			root = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
			path = Path.GetFullPath(path);
			string prefix = root + Path.DirectorySeparatorChar;
			var comparison = Application.platform == RuntimePlatform.WindowsEditor
				? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
			if (!path.StartsWith(prefix, comparison))
			{
				throw new IOException("The save is outside its inspected directory.");
			}

			// The scan root is the trust anchor; do not walk through links within it.
			CheckAttributes(root, allowMissing, false);
			string current = root;
			string[] segments = path.Substring(prefix.Length).Split(Path.DirectorySeparatorChar);
			for (int i = 0; i < segments.Length; i++)
			{
				current = Path.Combine(current, segments[i]);
				CheckAttributes(current, allowMissing, requireWritable && i == segments.Length - 1);
			}
		}

		private static void CheckAttributes(string path, bool allowMissing, bool requireWritable)
		{
			FileAttributes attributes;
			try
			{
				attributes = File.GetAttributes(path);
			}
			catch (FileNotFoundException) when (allowMissing)
			{
				return;
			}
			catch (DirectoryNotFoundException) when (allowMissing)
			{
				return;
			}

			if ((attributes & FileAttributes.ReparsePoint) != 0)
			{
				throw new IOException("Symbolic links and junctions cannot be edited or restored.");
			}
			if (requireWritable && (attributes & FileAttributes.ReadOnly) != 0)
			{
				throw new IOException("The save file is read-only.");
			}
		}

		public static void RestrictRecoveryDirectory(string directory)
		{
			if (Application.platform == RuntimePlatform.WindowsEditor)
			{
				using WindowsIdentity identity = WindowsIdentity.GetCurrent();
				var access = new DirectorySecurity();
				access.SetAccessRuleProtection(true, false);
				access.AddAccessRule(new FileSystemAccessRule(identity.User, FileSystemRights.FullControl,
					InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
					PropagationFlags.None, AccessControlType.Allow));
				new DirectoryInfo(directory).SetAccessControl(access);
			}
			else
			{
				const uint ownerReadWriteExecute = 0x1c0;
				RestrictUnix(directory, ownerReadWriteExecute);
			}
		}

		public static void RestrictStagedFile(string staged, string original)
		{
			if (Application.platform == RuntimePlatform.WindowsEditor)
			{
				if (original != null)
				{
					CopyWindowsSecurity(staged, original);
				}
			}
			else
			{
				const uint ownerReadWrite = 0x180;
				RestrictUnix(staged, ownerReadWrite);
			}
		}

		public static void PreserveMetadata(string staged, string original)
		{
			switch (Application.platform)
			{
				case RuntimePlatform.WindowsEditor:
					CopyWindowsSecurity(staged, original);
					const FileAttributes attributesToCopy = FileAttributes.Hidden | FileAttributes.System |
						FileAttributes.Archive | FileAttributes.NotContentIndexed | FileAttributes.Temporary;
					FileAttributes attributes = File.GetAttributes(original) & attributesToCopy;
					File.SetAttributes(staged, attributes == 0 ? FileAttributes.Normal : attributes);
					break;
				case RuntimePlatform.OSXEditor:
					// COPYFILE_METADATA copies stat, ACL and extended attributes, not file data.
					// No-follow flags prevent copying through a substituted symbolic link.
					const uint metadata = 7;
					const uint noFollow = (1u << 18) | (1u << 19);
					if (CopyFileMac(original, staged, IntPtr.Zero, metadata | noFollow) != 0)
					{
						throw new IOException($"Could not preserve save metadata: {new Win32Exception(Marshal.GetLastWin32Error()).Message}");
					}
					break;
				default:
					// Unity's managed API does not expose Unix modes or xattrs. GNU cp's
					// attributes-only operation copies explicit mode/ACL, owner and xattrs.
					// Do not publish if tools or filesystem cannot perform the copy.
					string args = "--attributes-only --no-dereference --no-target-directory " +
						$"--preserve=mode,ownership,xattr -- {ProcessRunner.Quote(original)} {ProcessRunner.Quote(staged)}";
					if (!ProcessRunner.TryRun("/bin/cp", args, out _, out string error))
					{
						throw new IOException($"Could not preserve save metadata: {error}");
					}
					break;
			}
		}

		private static void CopyWindowsSecurity(string staged, string original)
		{
			FileSecurity access = new FileInfo(original).GetAccessControl(
				AccessControlSections.Access | AccessControlSections.Owner | AccessControlSections.Group);
			access.SetAccessRuleProtection(true, true);
			new FileInfo(staged).SetAccessControl(access);
			if ((File.GetAttributes(original) & FileAttributes.Encrypted) != 0)
			{
				File.Encrypt(staged);
			}
		}

		private static void RestrictUnix(string path, uint mode)
		{
			// Darwin allow-ACL entries can grant access independently of chmod mode
			// bits. Remove inherited entries before any save content reaches the path.
			if (Application.platform == RuntimePlatform.OSXEditor &&
				!ProcessRunner.TryRun("/bin/chmod", $"-N {ProcessRunner.Quote(path)}", out _, out string error))
			{
				throw new IOException($"Could not remove inherited access rules: {error}");
			}

			if (Chmod(path, mode) != 0)
			{
				throw new IOException($"Could not restrict temporary save permissions: {new Win32Exception(Marshal.GetLastWin32Error()).Message}");
			}
		}

		// Require the filesystem's atomic no-replace rename; fail safely if unsupported.
		public static void MoveWithoutOverwrite(string source, string destination)
		{
			if (Application.platform == RuntimePlatform.WindowsEditor)
			{
				if (Directory.Exists(source))
				{
					Directory.Move(source, destination);
				}
				else
				{
					File.Move(source, destination);
				}
				return;
			}

			const int atCurrentDirectory = -100;
			const uint renameExclusiveMac = 0x00000004;
			const uint renameNoReplaceLinux = 1;
			int result = Application.platform == RuntimePlatform.OSXEditor
				? RenameMac(source, destination, renameExclusiveMac)
				: RenameLinux(atCurrentDirectory, source, atCurrentDirectory, destination, renameNoReplaceLinux);
			if (result == 0)
			{
				return;
			}

			int code = Marshal.GetLastWin32Error();
			const int noSuchFile = 2;
			if (code == noSuchFile)
			{
				throw new FileNotFoundException("The save no longer exists. Refresh the inspector.", source);
			}

			throw new IOException($"Could not safely move the save without replacing an existing file: {new Win32Exception(code).Message}");
		}

		[DllImport("libc", EntryPoint = "copyfile", SetLastError = true)]
		private static extern int CopyFileMac(string source, string destination, IntPtr state, uint flags);

		[DllImport("libc", EntryPoint = "chmod", SetLastError = true)]
		private static extern int Chmod(string path, uint mode);

		[DllImport("libc", EntryPoint = "renamex_np", SetLastError = true)]
		private static extern int RenameMac(string source, string destination, uint flags);

		[DllImport("libc", EntryPoint = "renameat2", SetLastError = true)]
		private static extern int RenameLinux(int sourceDirectory, string source, int destinationDirectory,
			string destination, uint flags);
	}
}
