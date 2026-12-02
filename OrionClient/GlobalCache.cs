using System.Collections.Concurrent;

namespace OrionClient
{
    public static class GlobalCache
    {
        public static readonly ConcurrentDictionary<string, string?> ServerLocation = new();
    }
}
