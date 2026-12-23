using System.Collections.Concurrent;

namespace TheGateKeeper.Server.ConnectionManager
{
    public interface IConnectionManager
    {
        void AddConnection(string connectionId);
        void RemoveConnection(string connectionId);
        int GetConnectionCount();
    }

    /// <summary>
    /// Counts the open SignalR connections. SignalR calls it from many threads at once, so it must be thread-safe.
    /// </summary>
    internal sealed class ConnectionManager : IConnectionManager
    {
        private readonly ConcurrentDictionary<string, byte> _connections = new();

        public void AddConnection(string connectionId)
        {
            _connections.TryAdd(connectionId, 0);
        }

        public void RemoveConnection(string connectionId)
        {
            _connections.TryRemove(connectionId, out _);
        }

        public int GetConnectionCount()
        {
            return _connections.Count;
        }
    }
}
