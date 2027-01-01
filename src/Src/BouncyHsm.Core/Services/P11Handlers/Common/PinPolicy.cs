using BouncyHsm.Core.Services.Contracts;
using System;
using System.Collections.Generic;
using System.Text;

namespace BouncyHsm.Core.Services.P11Handlers.Common;

internal static class PinPolicy
{
    public static void Check(ReadOnlySpan<byte> pin)
    {
        if (pin.Length < P11Constants.MinPinLength)
        {
            throw new RpcPkcs11Exception(Contracts.P11.CKR.CKR_PIN_LEN_RANGE, $"The PIN is too short. The minimum length is {P11Constants.MinPinLength}.");
        }

        if (pin.Length > P11Constants.MaxPinLen)
        {
            throw new RpcPkcs11Exception(Contracts.P11.CKR.CKR_PIN_LEN_RANGE, $"The PIN is too long. The maximum PIN length is {P11Constants.MaxPinLen}.");
        }
    }
}
