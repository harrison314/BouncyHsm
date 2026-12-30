using BouncyHsm.Core.Services.Contracts.Entities;
using MessagePack;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading.Tasks;

namespace BouncyHsm.Core;

internal partial class MessagepackBouncyHsmResolver
{
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static MessagePackSerializerOptions GetOptions()
    {
        MessagePackFormatterFactory factory = MessagePackFormatterFactory.Combine(new StorageObjectMementoMessagePackFormatterFactory(), MessagePackFormatterFactory.DefaultAot);
        return new MessagePackSerializerOptions(new MessagePackFormatterResolver(factory));

    }
}
