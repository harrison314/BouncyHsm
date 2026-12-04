using Net.Pkcs11Interop.Common;
using Net.Pkcs11Interop.HighLevelAPI;
using System;
using System.Collections.Generic;
using System.Text;

namespace Pkcs11Interop.Ext;

public static class IObjectHandleExtensions
{
    public static byte[] AsNaiveBytes(this IObjectHandle objectHandle)
    {
        ArgumentNullException.ThrowIfNull(objectHandle);

        if (Platform.NativeULongSize == 4)
        {
            return BitConverter.GetBytes((uint)objectHandle.ObjectId);
        }
        else
        {
            return BitConverter.GetBytes(objectHandle.ObjectId);
        }
    }
}
