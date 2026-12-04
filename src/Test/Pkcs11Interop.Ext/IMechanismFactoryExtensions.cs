using Net.Pkcs11Interop.Common;
using Net.Pkcs11Interop.HighLevelAPI;
using Net.Pkcs11Interop.HighLevelAPI.Factories;
using System;
using System.Collections.Generic;
using System.Text;

namespace Pkcs11Interop.Ext;

public static class IMechanismFactoryExtensions
{
    public static IMechanism Create(this IMechanismFactory factory, CKM type, IObjectHandle objectHandle)
    {
        ArgumentNullException.ThrowIfNull(objectHandle);

        return factory.Create(type, AsNaiveBytes(objectHandle));
    }

    private static byte[] AsNaiveBytes(IObjectHandle objectHandle)
    {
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
