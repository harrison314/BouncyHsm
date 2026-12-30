using BouncyHsm.Core.Services.Contracts.P11;
using MessagePack;
using MessagePack.Formatters;
using SerializerFoundation;
using System.Buffers;

namespace BouncyHsm.Core.Services.Contracts.Entities;

internal class StorageObjectMementoMessagePackFormatter<TWriteBuffer, TReadBuffer> : IMessagePackFormatter<TWriteBuffer, TReadBuffer, StorageObjectMemento?>
    where TWriteBuffer : struct, IWriteBuffer, allows ref struct
    where TReadBuffer : struct, IReadBuffer, allows ref struct
{
    public StorageObjectMementoMessagePackFormatter()
    {

    }

    public void Initialize(MessagePackFormatterResolver resolver)
    {
    }

    public void Serialize(ref TWriteBuffer writer, ref SerializeState state, StorageObjectMemento? value)
    {
        if (value == null)
        {
            writer.WriteNil();
            return;
        }

        writer.WriteArrayHeader(3);
        writer.WriteInt32(1); // Version
        writer.WriteBinary(value.Id.ToByteArray());
        this.WriteValues(ref writer, value.Values);
    }

    private void WriteValues(ref TWriteBuffer writer, IReadOnlyDictionary<CKA, IAttributeValue> values)
    {
        writer.WriteMapHeader(values.Count);

        foreach ((CKA attrType, IAttributeValue attrVal) in values)
        {
            writer.WriteArrayHeader(3);
            writer.WriteUInt32((uint)attrType);
            writer.WriteUInt32((uint)attrVal.TypeTag);

            switch (attrVal.TypeTag)
            {
                case AttrTypeTag.ByteArray:
                    writer.WriteBinary(attrVal.AsByteArray());
                    break;

                case AttrTypeTag.CkBool:
                    writer.WriteBoolean(attrVal.AsBool());
                    break;

                case AttrTypeTag.CkUint:
                    writer.WriteUInt32(attrVal.AsUint());
                    break;

                case AttrTypeTag.DateTime:
#pragma warning disable MsgPack104 // Formatter bypasses the resolver-configured string/DateTime formatter
                    writer.WriteString(attrVal.AsDate().ToString());
#pragma warning restore MsgPack104 // Formatter bypasses the resolver-configured string/DateTime formatter
                    break;

                case AttrTypeTag.String:
#pragma warning disable MsgPack104 // Formatter bypasses the resolver-configured string/DateTime formatter
                    writer.WriteString(attrVal.AsString());
#pragma warning restore MsgPack104 // Formatter bypasses the resolver-configured string/DateTime formatter
                    break;

                case AttrTypeTag.UintArray:
                    this.WriteUintArray(ref writer, attrVal);
                    break;

                case AttrTypeTag.CkAttributeArray:
                    this.WriteTemplate(ref writer, attrVal);
                    break;

                default:
                    throw new InvalidProgramException($"Enum value {attrVal.TypeTag} is not supported.");
            }
        }
    }

    public void Deserialize(ref TReadBuffer reader, ref DeserializeState state, ref StorageObjectMemento? value)
    {

        if (reader.ReadArrayHeader(ref state) != 3)
        {
            throw new InvalidDataException("Invalid array header in storage memento object.");
        }

        if (reader.ReadInt32() != 1)
        {
            throw new InvalidDataException("Invalid version in storage memento object.");
        }

        value = new StorageObjectMemento();
        value.Id = new Guid(this.ReadByteArray(ref reader));
        this.ReadValues(ref reader, ref state, value.Values);
    }

    private void ReadValues(ref TReadBuffer reader, ref DeserializeState state, Dictionary<CKA, IAttributeValue> values)
    {
        int attributesCount = reader.ReadMapHeader(ref state);
        for (int i = 0; i < attributesCount; i++)
        {
            if (reader.ReadArrayHeader(ref state) != 3)
            {
                throw new InvalidDataException("Invalid array header in attribute in storage memento object.");
            }

            CKA attrType = (CKA)reader.ReadUInt32();
            AttrTypeTag typeTag = (AttrTypeTag)reader.ReadUInt32();
#pragma warning disable MsgPack104 // Formatter bypasses the resolver-configured string/DateTime formatter
            IAttributeValue attrVal = typeTag switch
            {
                AttrTypeTag.ByteArray => AttributeValue.Create(this.ReadByteArray(ref reader)),
                AttrTypeTag.CkBool => AttributeValue.Create(reader.ReadBoolean()),
                AttrTypeTag.CkUint => AttributeValue.Create(reader.ReadUInt32()),
                AttrTypeTag.DateTime => AttributeValue.Create(CkDate.Parse(reader.ReadString())),
                AttrTypeTag.String => AttributeValue.Create(reader.ReadString() ?? string.Empty),
                AttrTypeTag.UintArray => AttributeValue.Create(this.ReadUintArray(ref reader, ref state)),
                AttrTypeTag.CkAttributeArray => this.ReadTemplate(ref reader, ref state),
                _ => throw new InvalidProgramException($"Enum value {typeTag} is not supported.")
            };
#pragma warning restore MsgPack104 // Formatter bypasses the resolver-configured string/DateTime formatter

            values.Add(attrType, attrVal);
        }
    }

    private byte[] ReadByteArray(ref TReadBuffer reader)
    {
        byte[] idBytes = reader.ReadBinary();

        if (idBytes.Length == 0)
        {
            return Array.Empty<byte>();
        }

        return idBytes;
    }

    private void WriteUintArray(ref TWriteBuffer writer, IAttributeValue attrVal)
    {
        uint[] uintArray = attrVal.AsUintArray();
        writer.WriteArrayHeader(uintArray.Length);
        for (int i = 0; i < uintArray.Length; i++)
        {
            writer.WriteUInt32(uintArray[i]);
        }
    }

    private uint[] ReadUintArray(ref TReadBuffer reader, ref DeserializeState state)
    {
        int header = reader.ReadArrayHeader(ref state);
        if (header == 0)
        {
            return Array.Empty<uint>();
        }

        uint[] array = new uint[header];
        for (int i = 0; i < array.Length; i++)
        {
            array[i] = reader.ReadUInt32();
        }

        return array;
    }

    private void WriteTemplate(ref TWriteBuffer writer, IAttributeValue attrVal)
    {
        this.WriteValues(ref writer, attrVal.AsCkAttributeArray());
    }

    private IAttributeValue ReadTemplate(ref TReadBuffer reader, ref DeserializeState state)
    {
        Dictionary<CKA, IAttributeValue> values = new Dictionary<CKA, IAttributeValue>();
        this.ReadValues(ref reader, ref state, values);

        return AttributeValue.Create(values);
    }
}