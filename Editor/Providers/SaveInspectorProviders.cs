using System;
using System.Collections.Generic;
using UnityEditor;

namespace DTech.DataPersistence.Editor
{
	internal static class SaveInspectorProviders
	{
		private static readonly SaveInspectorProvider _builtin = new UnityJsonSaveInspectorProvider();
		private static List<SaveInspectorProvider> _providers;
		private static string _discoveryError;

		public static bool TryResolve(SaveInspectorContext context, out SaveInspectorProvider provider, out string error)
		{
			if (_providers == null)
			{
				Discover();
			}

			if (_discoveryError != null)
			{
				provider = null;
				error = _discoveryError;
				return false;
			}

			return TryResolve(context, _providers, out provider, out error);
		}

		internal static bool TryResolve(SaveInspectorContext context, IReadOnlyList<SaveInspectorProvider> providers,
			out SaveInspectorProvider provider, out string error)
		{
			provider = null;
			try
			{
				foreach (SaveInspectorProvider candidate in providers)
				{
					if (!candidate.CanInspect(context))
					{
						continue;
					}

					if (provider != null)
					{
						error = $"Multiple Save Inspector providers match: {provider.GetType().Name}, {candidate.GetType().Name}. Make CanInspect predicates unambiguous.";
						provider = null;
						return false;
					}

					provider = candidate;
				}

				if (provider == null && _builtin.CanInspect(context))
				{
					provider = _builtin;
				}
			}
			catch (Exception)
			{
				provider = null;
				error = "A Save Inspector provider failed while identifying this format. Check its CanInspect implementation.";
				return false;
			}

			if (provider == null)
			{
				error = "Unsupported save format. Implement a SaveInspectorProvider in an Editor assembly to display or edit this save.";
				return false;
			}

			error = null;
			return true;
		}

		private static void Discover()
		{
			_providers = new List<SaveInspectorProvider>();
			foreach (Type type in TypeCache.GetTypesDerivedFrom<SaveInspectorProvider>())
			{
				if (type.IsAbstract || type.ContainsGenericParameters || type == typeof(UnityJsonSaveInspectorProvider))
				{
					continue;
				}

				try
				{
					_providers.Add((SaveInspectorProvider)Activator.CreateInstance(type, true));
				}
				catch (Exception)
				{
					_discoveryError = $"Could not create Save Inspector provider {type.FullName}. Provide a parameterless constructor.";
					return;
				}
			}
		}
	}
}
