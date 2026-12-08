using BouncyHsm.Core.Rpc;
using BouncyHsm.Core.Services.Contracts.Entities;
using BouncyHsm.Core.Services.Contracts.P11;
using BouncyHsm.Core.Services.P11Handlers.Common;
using Microsoft.Extensions.Logging;
using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Digests;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Security;
using System.Text;

namespace BouncyHsm.Core.Services.Contracts.Generators;

internal class Pkcs5Pbkd2KeyGenerator : IKeyGenerator
{
    private readonly Ckp_CkPkcs5Pbkd2Params2 pkcs5Pbkd2Params;
    private readonly ILogger<Pkcs5Pbkd2KeyGenerator> logger;
    private IReadOnlyDictionary<CKA, IAttributeValue>? template;

    public Pkcs5Pbkd2KeyGenerator(Ckp_CkPkcs5Pbkd2Params2 pkcs5Pbkd2Params, ILogger<Pkcs5Pbkd2KeyGenerator> logger)
    {
        this.pkcs5Pbkd2Params = pkcs5Pbkd2Params;
        this.logger = logger;
    }

    public void Init(IReadOnlyDictionary<CKA, IAttributeValue> template)
    {
        this.logger.LogTrace("Entering to init");

        this.CheckTemplate(template);

        this.template = template;
    }

    public SecretKeyObject Generate(SecureRandom secureRandom)
    {
        this.logger.LogTrace("Entering to Generate");

        System.Diagnostics.Debug.Assert(this.template != null);

        StorageObject storageObject = StorageObjectFactory.CreateEmpty(this.template);
        if (storageObject is not SecretKeyObject secretKeyObject)
        {
            throw new RpcPkcs11Exception(CKR.CKR_TEMPLATE_INCONSISTENT, "Derived storage object is not secret key.");
        }

        foreach (KeyValuePair<CKA, IAttributeValue> kvp in this.template)
        {
            if (kvp.Key == CKA.CKA_CLASS)
            {
                continue;
            }

            secretKeyObject.SetValue(kvp.Key, kvp.Value, false);
        }

        secretKeyObject.CkaKeyGenMechanism = CKM.CKM_PKCS5_PBKD2;

        uint length;
        if (this.template.TryGetValue(CKA.CKA_VALUE_LEN, out IAttributeValue? ckaLength))
        {
            length = ckaLength.AsUint();
        }
        else
        {
            length = secretKeyObject.GetMinimalSecretLen();
        }

        this.CheckLength(length);

        byte[] value = this.DeriveKey(length);
        secretKeyObject.SetSecret(value);

        this.logger.LogInformation("Created new seecret key {keyType} wit lenght {keyLength}.",
            secretKeyObject.CkaKeyType,
            value.Length);

        return secretKeyObject;
    }

    public override string ToString()
    {
        return "Pkcs5Pbkd2KeyGenerator";
    }

    private byte[] DeriveKey(uint length)
    {
        if (this.pkcs5Pbkd2Params.SaltSource != (uint)CKZ.CKZ_DATA_SPECIFIED_OR_CKZ_SALT_SPECIFIED)
        {
            this.logger.LogError("ulSaltCource in CK_PKCS5_PBKD2_PARAMS2 is not CKZ_SALT_SPECIFIED");
            throw new RpcPkcs11Exception(CKR.CKR_MECHANISM_PARAM_INVALID, $"ulSaltCource in CK_PKCS5_PBKD2_PARAMS2 is not CKZ_SALT_SPECIFIED");
        }

        if (this.pkcs5Pbkd2Params.PasswordUtf8 == null)
        {
            this.logger.LogError("pPassword in CK_PKCS5_PBKD2_PARAMS2 is null");
            throw new RpcPkcs11Exception(CKR.CKR_MECHANISM_PARAM_INVALID, $"pPassword in CK_PKCS5_PBKD2_PARAMS2 is null");
        }

        if (this.pkcs5Pbkd2Params.SaltSourceData == null)
        {
            this.logger.LogError("pSalt in CK_PKCS5_PBKD2_PARAMS2 is null");
            throw new RpcPkcs11Exception(CKR.CKR_MECHANISM_PARAM_INVALID, $"pSalt in CK_PKCS5_PBKD2_PARAMS2 is null");
        }

        if (this.pkcs5Pbkd2Params.PrfData != null)
        {
            this.logger.LogError("pPrf in CK_PKCS5_PBKD2_PARAMS2 is not null");
            throw new RpcPkcs11Exception(CKR.CKR_MECHANISM_PARAM_INVALID, $"pPrf in CK_PKCS5_PBKD2_PARAMS2 is not null");
        }

        if (this.pkcs5Pbkd2Params.Iterations == 0)
        {
            this.logger.LogError("ulIterationCount in CK_PKCS5_PBKD2_PARAMS2 is zero");
            throw new RpcPkcs11Exception(CKR.CKR_MECHANISM_PARAM_INVALID, $"ulIterationCount in CK_PKCS5_PBKD2_PARAMS2 is zero");
        }

        if (this.pkcs5Pbkd2Params.Iterations > (ulong)int.MaxValue)
        {
            this.logger.LogError("ulIterationCount in CK_PKCS5_PBKD2_PARAMS2 is greater than {maxValue}", int.MaxValue);
            throw new RpcPkcs11Exception(CKR.CKR_MECHANISM_PARAM_INVALID, $"ulIterationCount in CK_PKCS5_PBKD2_PARAMS2 is greater than {int.MaxValue}");
        }

        Pkcs5S2ParametersGenerator generator = new Pkcs5S2ParametersGenerator(this.GetPrfDigest());
        generator.Init(this.pkcs5Pbkd2Params.PasswordUtf8,
            this.pkcs5Pbkd2Params.SaltSourceData,
            Convert.ToInt32(this.pkcs5Pbkd2Params.Iterations));

        KeyParameter keyParameter = (KeyParameter)generator.GenerateDerivedMacParameters(Convert.ToInt32(length * 8));
        return keyParameter.GetKey();
    }

    private IDigest GetPrfDigest()
    {
        return (CKP)this.pkcs5Pbkd2Params.Prf switch
        {
            CKP.CKP_PKCS5_PBKD2_HMAC_SHA1 => new Sha1Digest(),
            CKP.CKP_PKCS5_PBKD2_HMAC_SHA224 => new Sha224Digest(),
            CKP.CKP_PKCS5_PBKD2_HMAC_SHA256 => new Sha256Digest(),
            CKP.CKP_PKCS5_PBKD2_HMAC_SHA384 => new Sha384Digest(),
            CKP.CKP_PKCS5_PBKD2_HMAC_SHA512 => new Sha512Digest(),
            CKP.CKP_PKCS5_PBKD2_HMAC_SHA512_224 => new Sha512tDigest(224),
            CKP.CKP_PKCS5_PBKD2_HMAC_SHA512_256 => new Sha512tDigest(256),
            CKP.CKP_PKCS5_PBKD2_HMAC_GOSTR3411 => throw new RpcPkcs11Exception(CKR.CKR_MECHANISM_PARAM_INVALID, $"Invalid PRF - {CKP.CKP_PKCS5_PBKD2_HMAC_GOSTR3411} is not supported."),
            _ => throw new RpcPkcs11Exception(CKR.CKR_MECHANISM_PARAM_INVALID, $"Invalid PRF {this.pkcs5Pbkd2Params.Prf}.")
        };
    }

    private void CheckLength(uint lengthInBytes)
    {
        bool mechanismFound = MechanismUtils.TryGetMechanismInfo(CKM.CKM_PKCS5_PBKD2, out P11Handlers.Common.MechanismInfo info);
        System.Diagnostics.Debug.Assert(mechanismFound);

        if (info.MinKeySize > lengthInBytes || info.MaxKeySize < lengthInBytes)
        {
            this.logger.LogError("Invalid key size for {Mechanism} actual key size {KeySizeInBits} B (The permitted range is between {MinKeySize} and {MaxKeySize} B).",
                CKM.CKM_PKCS5_PBKD2,
                lengthInBytes,
                info.MinKeySize,
                info.MaxKeySize);

            throw new RpcPkcs11Exception(CKR.CKR_KEY_SIZE_RANGE,
                $"Invalid key size for {CKM.CKM_PKCS5_PBKD2} actual key size {lengthInBytes} B (The permitted range is between {info.MinKeySize} and {info.MaxKeySize} B).");
        }
    }

    private void CheckTemplate(IReadOnlyDictionary<CKA, IAttributeValue> template)
    {
        if (template.ContainsKey(CKA.CKA_VALUE))
        {
            throw new RpcPkcs11Exception(CKR.CKR_TEMPLATE_INCONSISTENT,
              $"Attribute {CKA.CKA_VALUE} can not use in C_GenerateKey.");
        }

        if (template.TryGetValue(CKA.CKA_VALUE_LEN, out IAttributeValue? ckaLength)
            && ckaLength.AsUint() < 1)
        {
            throw new RpcPkcs11Exception(CKR.CKR_TEMPLATE_INCONSISTENT,
              $"Attribute {CKA.CKA_VALUE_LEN} is less than 1.");
        }

        if ((CKO)template.GetAttributeUint(CKA.CKA_CLASS, (uint)CKO.CKO_SECRET_KEY) != CKO.CKO_SECRET_KEY)
        {
            throw new RpcPkcs11Exception(CKR.CKR_TEMPLATE_INCONSISTENT,
              $"Attribute {CKA.CKA_CLASS} must be {CKO.CKO_SECRET_KEY}.");
        }
    }
}