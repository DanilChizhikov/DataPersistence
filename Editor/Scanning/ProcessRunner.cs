using System;
using System.Diagnostics;
using System.Text;

namespace DTech.DataPersistence.Editor
{
	internal static class ProcessRunner
	{
		private const int TimeoutMilliseconds = 5000;

		public static bool TryRun(string fileName, string arguments, out string standardOutput, out string error)
		{
			standardOutput = string.Empty;

			var startInfo = new ProcessStartInfo
			{
				FileName = fileName,
				Arguments = arguments,
				UseShellExecute = false,
				RedirectStandardOutput = true,
				RedirectStandardError = true,
				CreateNoWindow = true,
				StandardOutputEncoding = Encoding.UTF8,
			};

			try
			{
				using var process = Process.Start(startInfo);
				if (process == null)
				{
					error = $"Failed to start {fileName}.";
					return false;
				}
				
				standardOutput = process.StandardOutput.ReadToEnd();
				string standardError = process.StandardError.ReadToEnd();

				if (!process.WaitForExit(TimeoutMilliseconds))
				{
					TryKill(process);
					error = $"{fileName} timed out after {TimeoutMilliseconds} ms.";
					return false;
				}

				if (process.ExitCode != 0)
				{
					error = string.IsNullOrWhiteSpace(standardError)
						? $"{fileName} exited with code {process.ExitCode}."
						: standardError.Trim();

					return false;
				}
			}
			catch (Exception exception)
			{
				error = exception.Message;
				return false;
			}

			error = null;
			return true;
		}
		
		public static string Quote(string value)
		{
			if (string.IsNullOrEmpty(value))
			{
				return "\"\"";
			}

			string escaped = value.Replace("\\", "\\\\").Replace("\"", "\\\"");
			return $"\"{escaped}\"";
		}

		private static void TryKill(Process process)
		{
			try
			{
				process.Kill();
			}
			catch (Exception)
			{
				// ignored
			}
		}
	}
}