using System;
using System.Collections.Generic;
using System.Linq;

namespace CinecoreMac;

internal static class PlaybackQueueOrder
{
    public static T[] Sort<T>(IEnumerable<T> items, string mode, bool descending, Func<T, string> title, Func<T, string, double> property)
    {
        if (mode == "original") return (descending ? items.Reverse() : items).ToArray();
        if (mode == "title")
            return (descending ? items.OrderByDescending(title, StringComparer.CurrentCultureIgnoreCase)
                : items.OrderBy(title, StringComparer.CurrentCultureIgnoreCase)).ToArray();
        var indexed = items.Select(item => (Item: item, Value: property(item, mode)));
        // Unknown metadata stays at the end in both directions. LINQ ordering is stable for ties.
        return indexed.OrderBy(x => x.Value <= 0 || !double.IsFinite(x.Value))
            .ThenBy(x => x.Value > 0 && double.IsFinite(x.Value) ? (descending ? -x.Value : x.Value) : 0)
            .Select(x => x.Item).ToArray();
    }
}
