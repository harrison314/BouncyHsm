using BouncyHsm.Core.Services.Contracts;
using BouncyHsm.Core.Services.Contracts.Entities;
using BouncyHsm.Core.Services.Contracts.P11;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Numerics;
using System.Text;

namespace BouncyHsm.Core.Services.P11Handlers.Common;

internal static class CryptoObjectsExtensions
{
    public static void CheckAllowedMechanism(this KeyObject keyObject,
        CKM mechanism,
        ILogger logger,
        CKR invalidMechanismCkr = CKR.CKR_KEY_TYPE_INCONSISTENT)
    {
        CheckMechanismResult result = keyObject.MechanismIsAllowed(mechanism);
        if (result == CheckMechanismResult.NotAllowed)
        {
            logger.LogError("Object with id {ObjectId} does not have the {Mechanism} mechanism enabled in CKA_ALLOWED_MECHANISMS.",
                keyObject.Id,
                mechanism);
            throw new RpcPkcs11Exception(CKR.CKR_KEY_FUNCTION_NOT_PERMITTED,
                $"The mechanism {mechanism} is not allowed in CKA_ALLOWED_MECHANISMS on key object.");
        }

        if (result == CheckMechanismResult.InvalidMechanism)
        {
            logger.LogError("Object with id {ObjectId} is not a key type that the {Mechanism} mechanism can use.", keyObject.Id, mechanism);
            throw new RpcPkcs11Exception(invalidMechanismCkr,
                $"The mechanism {mechanism} can not be used with this type of key.");
        }
    }
}
