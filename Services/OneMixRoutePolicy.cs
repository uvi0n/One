using System;

namespace DynamicIsland.Services
{
    internal static class OneMixRoutePolicy
    {
        private static bool Same(string x, string y) => string.Equals(x ?? "", y ?? "", StringComparison.OrdinalIgnoreCase);

        internal static bool Restore(string destination, string[] prior, Func<int,string> get, Action<int,string> set)
        {
            bool complete = true;
            for (int role = 0; role < 2; role++)
                try
                {
                    if (!Same(get(role), destination)) continue;
                    set(role, prior[role]);
                    if (!Same(get(role), prior[role])) complete = false;
                }
                catch { complete = false; }
            return complete;
        }
    }
}
