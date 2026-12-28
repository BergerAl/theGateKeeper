namespace TheGateKeeper.Server.Logging
{
    /// <summary>
    /// Stands in for an exception whose text contained a secret or a stored value.
    /// </summary>
    internal sealed class MaskedException(Type originalType, string message, string text) : Exception(message)
    {
        public Type OriginalType => originalType;

        public override string ToString() => text;
    }
}
