namespace GameStudio.History
{
    internal sealed class EncodedPayloadDto
    {
        internal string Kind { get; }
        internal byte[] Bytes { get; }

        internal EncodedPayloadDto(string kind, byte[] bytes)
        {
            Kind = kind
                ?? throw new System.ArgumentNullException(nameof(kind));

            Bytes = bytes
                ?? throw new System.ArgumentNullException(nameof(bytes));
        }
    }
}
