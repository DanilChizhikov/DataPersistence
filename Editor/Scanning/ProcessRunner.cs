using System;
using System.Diagnostics;
using System.Text;
using System.Threading.Tasks;

namespace DTech.DataPersistence.Editor
{
	internal static class ProcessRunner
	{
		private const int TimeoutMilliseconds = 5000;

		public static bool TryRun(string fileName, string arguments, out string standardOutput, out string error,
			int timeoutMilliseconds = TimeoutMilliseconds)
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
				var timer = Stopwatch.StartNew();
				using var process = Process.Start(startInfo);
				if (process == null)
				{
					error = $"Failed to start {fileName}.";
					return false;
				}
				
				// Drain both pipes simultaneously, even if the child writes only to stderr.
				Task<string> output = process.StandardOutput.ReadToEndAsync();
				Task<string> errors = process.StandardError.ReadToEndAsync();
				if (!process.WaitForExit(Remaining(timer, timeoutMilliseconds)) ||
					!Task.WaitAll(new Task[] { output, errors }, Remaining(timer, timeoutMilliseconds)))
				{
					TryKill(process);
					ObserveFault(output);
					ObserveFault(errors);
					error = $"{fileName} timed out after {timeoutMilliseconds} ms.";
					return false;
				}

				standardOutput = output.Result;
				string standardError = errors.Result;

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

		private static int Remaining(Stopwatch timer, int timeoutMilliseconds)
		{
			return (int)Math.Max(0L, timeoutMilliseconds - timer.ElapsedMilliseconds);
		}

		private static void ObserveFault(Task task)
		{
			// Closing a timed-out process may fault its pending readers after we have returned.
			_ = task.ContinueWith(faulted => { _ = faulted.Exception; }, default, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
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