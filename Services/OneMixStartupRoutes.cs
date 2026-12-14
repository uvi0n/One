using System;
using System.Collections.Generic;

namespace DynamicIsland.Services
{

// One restore per app process and output. A failed driver/session handoff is never retried
// continuously against the same running process, including when a track pauses and resumes.
internal sealed class OneMixStartupRoutes
{
    private readonly Dictionary<string, uint> attempted = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase);

    internal static bool Eligible(int savedLevel, bool active, bool adjustable, int processCount, bool reservedOutput) =>
        savedLevel >= 0 && active && adjustable && processCount == 1 && !reservedOutput;

    internal bool IsDue(string key, uint pid) => pid != 0 && (!attempted.TryGetValue(key, out uint previous) || previous != pid);

    internal bool Claim(string key, uint pid)
    {
        if (!IsDue(key, pid)) return false;
        attempted[key] = pid;
        return true;
    }

    internal void Reset() => attempted.Clear();
}}
