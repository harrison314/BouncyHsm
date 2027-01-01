using BouncyHsm.Core.Services.Contracts;
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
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

    public static bool IsPinBad(string? pin, [NotNullWhen(true)] out string? message)
    {
        if (pin == null)
        {
            message = null;
            return false;
        }

        byte[] pinBytes = Encoding.UTF8.GetBytes(pin);
        if (pinBytes.Length < P11Constants.MinPinLength)
        {
            message = $"The PIN is too short. The minimum length is {P11Constants.MinPinLength}.";
            return true;
        }

        if (pinBytes.Length > P11Constants.MaxPinLen)
        {
            message = $"The PIN is too long. The maximum PIN length is {P11Constants.MaxPinLen}.";
            return true;
        }

        message = null;
        return false;
    }
}
