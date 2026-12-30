using MessagePack;

namespace BouncyHsm.Core.Services.Contracts.Entities;

public sealed partial class StorageObjectMementoMessagePackFormatterFactory : MessagePackFormatterFactory
{
    public StorageObjectMementoMessagePackFormatterFactory()
    {
    }

    public override object? CreateFormatter<TWriteBuffer, TReadBuffer>(Type type)
    {
        if (type == typeof(StorageObjectMemento))
        {
            return new StorageObjectMementoMessagePackFormatter<TWriteBuffer, TReadBuffer>();
        }

        return null;
    }
}
