using BouncyHsm.Core.Rpc;
using BouncyHsm.Core.Services.Contracts;
using BouncyHsm.Core.Services.Contracts.Entities;
using BouncyHsm.Core.Services.Contracts.Generators;
using BouncyHsm.Core.Services.Contracts.Generators.PrfDataParams;
using BouncyHsm.Core.Services.Contracts.P11;
using BouncyHsm.Core.Services.P11Handlers.Common;
using Microsoft.Extensions.Logging;
using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Digests;
using Org.BouncyCastle.Security;
using System.Threading;

namespace BouncyHsm.Core.Services.P11Handlers;

public partial class DeriveKeyHandler : IRpcRequestHandler<DeriveKeyRequest, DeriveKeyEnvelope>
{
    private readonly IP11HwServices hwServices;
    private readonly ILoggerFactory loggerFactory;
    private readonly ILogger<DeriveKeyHandler> logger;

    public DeriveKeyHandler(IP11HwServices hwServices, ILoggerFactory loggerFactory, ILogger<DeriveKeyHandler> logger)
    {
        this.hwServices = hwServices;
        this.loggerFactory = loggerFactory;
        this.logger = logger;
    }

    public async Task<DeriveKeyEnvelope> Handle(DeriveKeyRequest request, CancellationToken cancellationToken)
    {
        this.logger.LogTrace("Entering to Handle with sessionId {SessionId}.", request.SessionId);

        IMemorySession memorySession = this.hwServices.ClientAppCtx.EnsureMemorySession(request.AppId);
        await memorySession.CheckIsSlotPlugged(request.SessionId, this.hwServices, cancellationToken);
        IP11Session p11Session = memorySession.EnsureSession(request.SessionId);

        IReadOnlyDictionary<CKA, IAttributeValue> keyTemplate = AttrTypeUtils.BuildDictionaryTemplate(request.Template);

        KeyObject baseKeyObject = await this.hwServices.FindObjectByHandle<KeyObject>(memorySession,
            p11Session,
            request.BaseKeyHandle,
            cancellationToken);

        if (!baseKeyObject.CkaDerive)
        {
            this.logger.LogError("Object {ObjectId} can not enable drive.", baseKeyObject.Id);
            throw new RpcPkcs11Exception(CKR.CKR_KEY_FUNCTION_NOT_PERMITTED, "Object can not enable drive.");
        }

        IReadOnlyDictionary<CKA, IAttributeValue> extendedKeyTemplate = this.ApplyDeriveTemplate(keyTemplate, baseKeyObject);

        IDeriveKeyGenerator generator = await this.CreateDeriveKeyGenerator(request.Mechanism, memorySession, p11Session, cancellationToken);
        baseKeyObject.CheckAllowedMechanism((CKM)request.Mechanism.MechanismType, this.logger);
        generator.Init(extendedKeyTemplate);
        SecretKeyObject keyObject = generator.Generate(baseKeyObject);

        keyObject.ReComputeAttributes();
        keyObject.Validate();

        uint handle = await this.hwServices.StoreObject(memorySession,
            p11Session,
            keyObject,
            cancellationToken);

        if (this.logger.IsEnabled(LogLevel.Information))
        {
            this.logger.LogInformation("Create new symmetric key using {generator}. Key <Id: {publicKeyId}, CK_ID: {publicKeyCkId}, CK_LABEL: {publicKeyCkLabel}>",
                generator.ToString(),
                keyObject.Id,
                Convert.ToHexString(keyObject.CkaId),
                keyObject.CkaLabel);
        }

        return new DeriveKeyEnvelope()
        {
            Rv = (uint)CKR.CKR_OK,
            Data = new DeriveKeyData()
            {
                KeyHandle = handle
            }
        };
    }

    private IReadOnlyDictionary<CKA, IAttributeValue> ApplyDeriveTemplate(IReadOnlyDictionary<CKA, IAttributeValue> keyTemplate, KeyObject baseKeyObject)
    {
        this.logger.LogTrace("Entering to ApplyDeriveTemplate.");

        return baseKeyObject switch
        {
            SecretKeyObject secretKeyObject => AttrObjectTemplateUtils.MergeTemplates(baseKeyObject,
                secretKeyObject.CkaDeriveTemplate,
                keyTemplate,
                this.logger),
            PrivateKeyObject privateKeyObject => AttrObjectTemplateUtils.MergeTemplates(baseKeyObject,
               privateKeyObject.CkaDeriveTemplate,
               keyTemplate,
               this.logger),

            _ => keyTemplate
        };
    }

    private async ValueTask<IDeriveKeyGenerator> CreateDeriveKeyGenerator(MechanismValue mechanism, IMemorySession memorySession, IP11Session p11Session, CancellationToken cancellationToken)
    {
        this.logger.LogTrace("Entering to CreateDeriveKeyGenerator with mechanism type {mechanismType}", (CKM)mechanism.MechanismType);

        MechanismUtils.CheckMechanism(mechanism, MechanismCkf.CKF_DERIVE);
        CKM ckMechanism = (CKM)mechanism.MechanismType;

        return ckMechanism switch
        {
            CKM.CKM_MD2_KEY_DERIVATION => new DigestDeriveKeyGenerator(new MD2Digest(), CKM.CKM_MD2_KEY_DERIVATION, this.loggerFactory.CreateLogger<DigestDeriveKeyGenerator>()),
            CKM.CKM_MD5_KEY_DERIVATION => new DigestDeriveKeyGenerator(new MD5Digest(), CKM.CKM_MD5_KEY_DERIVATION, this.loggerFactory.CreateLogger<DigestDeriveKeyGenerator>()),
            CKM.CKM_SHA1_KEY_DERIVATION => new DigestDeriveKeyGenerator(new Sha1Digest(), CKM.CKM_SHA1_KEY_DERIVATION, this.loggerFactory.CreateLogger<DigestDeriveKeyGenerator>()),
            CKM.CKM_SHA224_KEY_DERIVATION => new DigestDeriveKeyGenerator(new Sha224Digest(), CKM.CKM_SHA224_KEY_DERIVATION, this.loggerFactory.CreateLogger<DigestDeriveKeyGenerator>()),
            CKM.CKM_SHA256_KEY_DERIVATION => new DigestDeriveKeyGenerator(new Sha256Digest(), CKM.CKM_SHA256_KEY_DERIVATION, this.loggerFactory.CreateLogger<DigestDeriveKeyGenerator>()),
            CKM.CKM_SHA384_KEY_DERIVATION => new DigestDeriveKeyGenerator(new Sha384Digest(), CKM.CKM_SHA384_KEY_DERIVATION, this.loggerFactory.CreateLogger<DigestDeriveKeyGenerator>()),
            CKM.CKM_SHA512_KEY_DERIVATION => new DigestDeriveKeyGenerator(new Sha512Digest(), CKM.CKM_SHA512_KEY_DERIVATION, this.loggerFactory.CreateLogger<DigestDeriveKeyGenerator>()),
            CKM.CKM_SHA512_224_KEY_DERIVATION => new DigestDeriveKeyGenerator(new Sha512tDigest(224), CKM.CKM_SHA512_224_KEY_DERIVATION, this.loggerFactory.CreateLogger<DigestDeriveKeyGenerator>()),
            CKM.CKM_SHA512_256_KEY_DERIVATION => new DigestDeriveKeyGenerator(new Sha512tDigest(256), CKM.CKM_SHA512_256_KEY_DERIVATION, this.loggerFactory.CreateLogger<DigestDeriveKeyGenerator>()),
            CKM.CKM_SHA3_224_KEY_DERIVATION => new DigestDeriveKeyGenerator(new Sha3Digest(224), CKM.CKM_SHA3_224_KEY_DERIVATION, this.loggerFactory.CreateLogger<DigestDeriveKeyGenerator>()),
            CKM.CKM_SHA3_256_KEY_DERIVATION => new DigestDeriveKeyGenerator(new Sha3Digest(256), CKM.CKM_SHA3_256_KEY_DERIVATION, this.loggerFactory.CreateLogger<DigestDeriveKeyGenerator>()),
            CKM.CKM_SHA3_384_KEY_DERIVATION => new DigestDeriveKeyGenerator(new Sha3Digest(384), CKM.CKM_SHA3_384_KEY_DERIVATION, this.loggerFactory.CreateLogger<DigestDeriveKeyGenerator>()),
            CKM.CKM_SHA3_512_KEY_DERIVATION => new DigestDeriveKeyGenerator(new Sha3Digest(512), CKM.CKM_SHA3_512_KEY_DERIVATION, this.loggerFactory.CreateLogger<DigestDeriveKeyGenerator>()),
            CKM.CKM_BLAKE2B_160_KEY_DERIVE => new DigestDeriveKeyGenerator(new Blake2bDigest(160), CKM.CKM_BLAKE2B_160_KEY_DERIVE, this.loggerFactory.CreateLogger<DigestDeriveKeyGenerator>()),
            CKM.CKM_BLAKE2B_256_KEY_DERIVE => new DigestDeriveKeyGenerator(new Blake2bDigest(256), CKM.CKM_BLAKE2B_256_KEY_DERIVE, this.loggerFactory.CreateLogger<DigestDeriveKeyGenerator>()),
            CKM.CKM_BLAKE2B_384_KEY_DERIVE => new DigestDeriveKeyGenerator(new Blake2bDigest(384), CKM.CKM_BLAKE2B_384_KEY_DERIVE, this.loggerFactory.CreateLogger<DigestDeriveKeyGenerator>()),
            CKM.CKM_BLAKE2B_512_KEY_DERIVE => new DigestDeriveKeyGenerator(new Blake2bDigest(512), CKM.CKM_BLAKE2B_512_KEY_DERIVE, this.loggerFactory.CreateLogger<DigestDeriveKeyGenerator>()),
            CKM.CKM_SHAKE_128_KEY_DERIVATION => new DigestXofDeriveKeyGenerator(new ShakeDigest(128), CKM.CKM_SHAKE_128_KEY_DERIVATION, this.loggerFactory.CreateLogger<DigestDeriveKeyGenerator>()),
            CKM.CKM_SHAKE_256_KEY_DERIVATION => new DigestXofDeriveKeyGenerator(new ShakeDigest(256), CKM.CKM_SHAKE_256_KEY_DERIVATION, this.loggerFactory.CreateLogger<DigestDeriveKeyGenerator>()),

            CKM.CKM_CONCATENATE_BASE_AND_DATA => new ConcatBaseAndDataDeriveKeyGenerator(this.GetRawDataParameter(mechanism), this.loggerFactory.CreateLogger<ConcatBaseAndDataDeriveKeyGenerator>()),
            CKM.CKM_CONCATENATE_DATA_AND_BASE => new ConcatDataAndBaseDeriveKeyGenerator(this.GetRawDataParameter(mechanism), this.loggerFactory.CreateLogger<ConcatDataAndBaseDeriveKeyGenerator>()),
            CKM.CKM_XOR_BASE_AND_DATA => new XorBaseAndDataDeriveKeyGenerator(this.GetRawDataParameter(mechanism), this.loggerFactory.CreateLogger<XorBaseAndDataDeriveKeyGenerator>()),
            CKM.CKM_CONCATENATE_BASE_AND_KEY => new ConcatBaseAndKeyDeriveKeyGenerator(await this.GetSecretKey(mechanism, memorySession, p11Session), this.loggerFactory.CreateLogger<ConcatBaseAndKeyDeriveKeyGenerator>()),
            CKM.CKM_EXTRACT_KEY_FROM_KEY => this.CreateExtractKeyGenerator(mechanism),

            CKM.CKM_ECDH1_DERIVE => this.CreateEcdh1DeriveGenerator(mechanism),
            CKM.CKM_ECDH1_COFACTOR_DERIVE => this.CreateEcdh1DeriveGenerator(mechanism),

            CKM.CKM_AES_ECB_ENCRYPT_DATA => new AesDeriveKeyGenerator(CipherUtilities.GetCipher("AES/ECB/NOPADDING"), CKM.CKM_AES_ECB_ENCRYPT_DATA, this.GetRawDataParameter(mechanism), null, this.loggerFactory.CreateLogger<AesDeriveKeyGenerator>()),
            CKM.CKM_AES_CBC_ENCRYPT_DATA => this.CreateAesCbcEncryptionGenerator(mechanism),

            CKM.CKM_HKDF_DERIVE => await this.CreateHkdfGenerator(mechanism, memorySession, p11Session, cancellationToken),

            CKM.CKM_CAMELLIA_ECB_ENCRYPT_DATA => new CamelliaDeriveKeyGenerator(CipherUtilities.GetCipher("CAMELLIA/ECB/NOPADDING"), CKM.CKM_CAMELLIA_ECB_ENCRYPT_DATA, this.GetRawDataParameter(mechanism), null, this.loggerFactory.CreateLogger<CamelliaDeriveKeyGenerator>()),
            CKM.CKM_CAMELLIA_CBC_ENCRYPT_DATA => this.CreateCamelliaCbcEncryptionGenerator(mechanism),

            CKM.CKM_SP800_108_COUNTER_KDF => await this.CreateSp800_108CounterKdf(mechanism, memorySession, p11Session, cancellationToken),
            CKM.CKM_SP800_108_DOUBLE_PIPELINE_KDF => await this.CreateSp800_108DoublePipelineKdf(mechanism, memorySession, p11Session, cancellationToken),
            CKM.CKM_SP800_108_FEEDBACK_KDF => await this.CreateSp800_108FeedbackKdf(mechanism, memorySession, p11Session, cancellationToken),

            _ => throw new RpcPkcs11Exception(CKR.CKR_MECHANISM_INVALID, $"Invalid mechanism {ckMechanism} for derive key.")
        };
    }

    private IDeriveKeyGenerator CreateExtractKeyGenerator(MechanismValue mechanism)
    {
        this.logger.LogTrace("Entering to CreateExtractKeyGenerator.");

        try
        {
            CkP_ExtractParams extractParams = MessagePack.MessagePackSerializer.Deserialize<CkP_ExtractParams>(mechanism.MechanismParamMp, MessagepackBouncyHsmResolver.GetOptions());
            return new ExtractKeyFromKeyDeriveKeyGenerator((int)extractParams.Value, this.loggerFactory.CreateLogger<ExtractKeyFromKeyDeriveKeyGenerator>());
        }
        catch (Exception ex)
        {
            this.logger.LogError(ex, "Error during decode CkP_ExtractParams.");
            throw new RpcPkcs11Exception(CKR.CKR_MECHANISM_PARAM_INVALID, $"Invalid parameter for mechanism {(CKM)mechanism.MechanismType}.", ex);
        }
    }

    private IDeriveKeyGenerator CreateEcdh1DeriveGenerator(MechanismValue mechanism)
    {
        this.logger.LogTrace("Entering to CreateEcdh1DeriveGenerator.");

        try
        {
            Ckp_CkEcdh1DeriveParams deriveParams = MessagePack.MessagePackSerializer.Deserialize<Ckp_CkEcdh1DeriveParams>(mechanism.MechanismParamMp, MessagepackBouncyHsmResolver.GetOptions());

            if (deriveParams.PublicData == null)
            {
                this.logger.LogError("pPublicData in CK_ECDH1_DERIVE_PARAMS is null for mechanism {mechanism}.", (CKM)mechanism.MechanismType);
                throw new RpcPkcs11Exception(CKR.CKR_MECHANISM_PARAM_INVALID, "pPublicData in CK_ECDH1_DERIVE_PARAMS is null.");
            }

            Ecdh1DeriveParams ecDeriveParams = new Ecdh1DeriveParams((CKD)deriveParams.Kdf,
                deriveParams.PublicData,
                deriveParams.SharedData);

            return ((CKM)mechanism.MechanismType) switch
            {
                CKM.CKM_ECDH1_DERIVE => new Ecdh1DeriveKeyGenerator(ecDeriveParams, this.loggerFactory.CreateLogger<Ecdh1DeriveKeyGenerator>()),
                CKM.CKM_ECDH1_COFACTOR_DERIVE => new Ecdh1CofactorDeriveKeyGenerator(ecDeriveParams, this.loggerFactory.CreateLogger<Ecdh1CofactorDeriveKeyGenerator>()),
                _ => throw new InvalidParameterException($"Enum value {(CKM)mechanism.MechanismType} is not supported.")
            };
        }
        catch (RpcPkcs11Exception)
        {
            throw;
        }
        catch (Exception ex)
        {
            this.logger.LogError(ex, "Error during decode Ckp_CkEcdh1DeriveParams.");
            throw new RpcPkcs11Exception(CKR.CKR_MECHANISM_PARAM_INVALID, $"Invalid parameter for mechanism {(CKM)mechanism.MechanismType}.", ex);
        }
    }

    private AesDeriveKeyGenerator CreateAesCbcEncryptionGenerator(MechanismValue mechanism)
    {
        this.logger.LogTrace("Entering to CreateAesCbcEncryptionGenerator.");

        try
        {
            Ckp_CkAesCbcEnryptDataParams cbcEncryptData = MessagePack.MessagePackSerializer.Deserialize<Ckp_CkAesCbcEnryptDataParams>(mechanism.MechanismParamMp, MessagepackBouncyHsmResolver.GetOptions());

            return new AesDeriveKeyGenerator(CipherUtilities.GetCipher("AES/CBC/NOPADDING"),
                CKM.CKM_AES_CBC_ENCRYPT_DATA,
                cbcEncryptData.Data,
                cbcEncryptData.Iv,
                this.loggerFactory.CreateLogger<AesDeriveKeyGenerator>());
        }
        catch (Exception ex)
        {
            this.logger.LogError(ex, "Error during decode Ckp_CkAesCbcEnryptDataParams.");
            throw new RpcPkcs11Exception(CKR.CKR_MECHANISM_PARAM_INVALID, $"Invalid parameter for mechanism {(CKM)mechanism.MechanismType}.", ex);
        }
    }

    private byte[] GetRawDataParameter(MechanismValue mechanism)
    {
        this.logger.LogTrace("Entering to GetRawDataParameter.");

        try
        {
            CkP_KeyDerivationStringData rawDataParams = MessagePack.MessagePackSerializer.Deserialize<CkP_KeyDerivationStringData>(mechanism.MechanismParamMp, MessagepackBouncyHsmResolver.GetOptions());
            return rawDataParams.Data;
        }
        catch (Exception ex)
        {
            this.logger.LogError(ex, "Error during decode CkP_RawDataParams.");
            throw new RpcPkcs11Exception(CKR.CKR_MECHANISM_PARAM_INVALID, $"Invalid parameter for mechanism {(CKM)mechanism.MechanismType}.", ex);
        }
    }

    private async ValueTask<SecretKeyObject> GetSecretKey(MechanismValue mechanism, IMemorySession memorySession, IP11Session p11Session)
    {
        this.logger.LogTrace("Entering to GetSecretKey.");

        try
        {
            CkP_CkObjectHandle rawDataParams = MessagePack.MessagePackSerializer.Deserialize<CkP_CkObjectHandle>(mechanism.MechanismParamMp, MessagepackBouncyHsmResolver.GetOptions());
            this.logger.LogDebug("Read CkP_CkObjectHandle with handle {Handle}.", rawDataParams.Handle);

            SecretKeyObject keyObject = await this.hwServices.FindObjectByHandle<SecretKeyObject>(memorySession,
                p11Session,
                rawDataParams.Handle,
                default);

            if (!keyObject.CkaDerive)
            {
                this.logger.LogError("Key object {KeyObjectId} from mechanism parameter can not allowed derive.", keyObject.Id);
                throw new RpcPkcs11Exception(CKR.CKR_MECHANISM_PARAM_INVALID, "Key object from mechanism parameter can not allowed derive.");
            }

            keyObject.CheckAllowedMechanism((CKM)mechanism.MechanismType, this.logger);

            return keyObject;
        }
        catch (RpcPkcs11Exception)
        {
            throw;
        }
        catch (Exception ex)
        {
            this.logger.LogError(ex, "Error during decode CkP_CkObjectHandle.");
            throw new RpcPkcs11Exception(CKR.CKR_MECHANISM_PARAM_INVALID, $"Invalid parameter for mechanism {(CKM)mechanism.MechanismType}.", ex);
        }
    }

    private async Task<HkdfDeriveKeyGenerator> CreateHkdfGenerator(MechanismValue mechanism,
        IMemorySession memorySession,
        IP11Session p11Session,
        CancellationToken cancellationToken)
    {
        this.logger.LogTrace("Entering to CreateHkdfGenerator.");

        try
        {
            Ckp_CkHkdfParams hkdfParams = MessagePack.MessagePackSerializer.Deserialize<Ckp_CkHkdfParams>(mechanism.MechanismParamMp, MessagepackBouncyHsmResolver.GetOptions());

            SecretKeyObject? keyObject = null;
            if (hkdfParams.SaltType == HkdfDeriveKeyGenerator.CKF_HKDF_SALT_KEY)
            {
                KeyObject plyinKeyObject = await this.hwServices.FindObjectByHandle<KeyObject>(memorySession,
                            p11Session,
                            hkdfParams.SaltKey,
                            cancellationToken);

                if (plyinKeyObject is SecretKeyObject secretKeyObject)
                {
                    keyObject = secretKeyObject;
                }
                else
                {
                    throw new RpcPkcs11Exception(CKR.CKR_KEY_TYPE_INCONSISTENT,
                        $"Salt key with handle {hkdfParams.SaltKey} is not secret key.");
                }
            }

            IDigest? digest = DigestUtils.TryGetDigest((CKM)hkdfParams.HashMechanism);
            if (digest == null)
            {
                throw new RpcPkcs11Exception(CKR.CKR_MECHANISM_PARAM_INVALID,
                   $"Invalid value of prfHashMechanism in CK_HKDF_PARAMS - is not digest or is not supported. Value {(CKM)hkdfParams.HashMechanism}.");
            }

            return new HkdfDeriveKeyGenerator(hkdfParams,
                keyObject,
                digest,
                this.loggerFactory.CreateLogger<HkdfDeriveKeyGenerator>());
        }
        catch (RpcPkcs11Exception)
        {
            throw;
        }
        catch (Exception ex)
        {
            this.logger.LogError(ex, "Error during decode Ckp_CkHkdfParams.");
            throw new RpcPkcs11Exception(CKR.CKR_MECHANISM_PARAM_INVALID, $"Invalid parameter for mechanism {(CKM)mechanism.MechanismType}.", ex);
        }
    }

    private CamelliaDeriveKeyGenerator CreateCamelliaCbcEncryptionGenerator(MechanismValue mechanism)
    {
        this.logger.LogTrace("Entering to CreateCamelliaCbcEncryptionGenerator.");

        try
        {
            Ckp_CkCamelliaCbcEncryptDataParams cbcEncryptData = MessagePack.MessagePackSerializer.Deserialize<Ckp_CkCamelliaCbcEncryptDataParams>(mechanism.MechanismParamMp, MessagepackBouncyHsmResolver.GetOptions());

            if (cbcEncryptData.Iv == null || cbcEncryptData.Iv.Length != 16)
            {
                this.logger.LogError("Invalid IV in CK_CAMELLIA_CBC_ENCRYPT_DATA_PARAMS. Must be present with length 16B. Actual length: {IvLength}.",
                    cbcEncryptData.Iv?.Length ?? 0);

                throw new RpcPkcs11Exception(CKR.CKR_MECHANISM_PARAM_INVALID,
                    $"Invalid IV in CK_CAMELLIA_CBC_ENCRYPT_DATA_PARAMS. Must be present with length 16B.");
            }

            if (cbcEncryptData.Data.Length % 16 != 0)
            {
                this.logger.LogError("Invalid Data in CK_CAMELLIA_CBC_ENCRYPT_DATA_PARAMS. Must be present with length must be a multiple of 16B. Actual length: {IvLength}.",
                    cbcEncryptData.Data.Length);

                throw new RpcPkcs11Exception(CKR.CKR_MECHANISM_PARAM_INVALID,
                    $"Invalid Data in CK_CAMELLIA_CBC_ENCRYPT_DATA_PARAMS. Must be present with length must be a multiple of 16B.");
            }

            return new CamelliaDeriveKeyGenerator(CipherUtilities.GetCipher("CAMELLIA/CBC/NOPADDING"),
                CKM.CKM_CAMELLIA_CBC_ENCRYPT_DATA,
                cbcEncryptData.Data,
                cbcEncryptData.Iv,
                this.loggerFactory.CreateLogger<CamelliaDeriveKeyGenerator>());
        }
        catch (RpcPkcs11Exception)
        {
            throw;
        }
        catch (Exception ex)
        {
            this.logger.LogError(ex, "Error during decode Ckp_CkCamelliaCbcEncryptDataParams.");
            throw new RpcPkcs11Exception(CKR.CKR_MECHANISM_PARAM_INVALID, $"Invalid parameter for mechanism {(CKM)mechanism.MechanismType}.", ex);
        }
    }

    private async Task<Sp800_108CounterDeriveKeyGenerator> CreateSp800_108CounterKdf(MechanismValue mechanism, IMemorySession memorySession, IP11Session p11Session, CancellationToken cancellationToken)
    {
        this.logger.LogTrace("Entering to CreateS800_108CounterKdf.");

        try
        {
            Ckp_CkSp800_108KdfParams sp800KdfParams = MessagePack.MessagePackSerializer.Deserialize<Ckp_CkSp800_108KdfParams>(mechanism.MechanismParamMp, MessagepackBouncyHsmResolver.GetOptions());

            if (sp800KdfParams.AdditionalDerivedKeysCount > 0)
            {
                this.logger.LogError("Additional derived params is not supported for CKM_SP800_108_COUNTER_KDF mechanism.");
                throw new RpcPkcs11Exception(CKR.CKR_GENERAL_ERROR,
                    $"Additional derived params is not supported for CKM_SP800_108_COUNTER_KDF mechanism.");
            }

            CKM prfType = (CKM)sp800KdfParams.PrfType;
            if (MacUtils.TryGetPrf(prfType) == null)
            {
                this.logger.LogError("Invalid mechanism for prfType {PrfType} in CKM_SP800_108_COUNTER_KDF mechanism.", prfType);
                throw new RpcPkcs11Exception(CKR.CKR_MECHANISM_PARAM_INVALID,
                        $"Invalid mechanism for prfType {prfType} in CKM_SP800_108_COUNTER_KDF mechanism.");
            }

            IPrfDataParam[] prfParams = await PrfDataParamFactory.Create(sp800KdfParams.DataParams,
                this.hwServices,
                memorySession,
                p11Session,
                CKM.CKM_SP800_108_COUNTER_KDF,
                cancellationToken);

            return new Sp800_108CounterDeriveKeyGenerator(prfType,
                prfParams,
                this.loggerFactory.CreateLogger<Sp800_108CounterDeriveKeyGenerator>());
        }
        catch (RpcPkcs11Exception)
        {
            throw;
        }
        catch (Exception ex)
        {
            this.logger.LogError(ex, "Error during decode CreateS800_108CounterKdf.");
            throw new RpcPkcs11Exception(CKR.CKR_MECHANISM_PARAM_INVALID, $"Invalid parameter for mechanism {(CKM)mechanism.MechanismType}.", ex);
        }
    }

    private async Task<Sp800_108DoublePipelineDeriveKeyGenerator> CreateSp800_108DoublePipelineKdf(MechanismValue mechanism, IMemorySession memorySession, IP11Session p11Session, CancellationToken cancellationToken)
    {
        this.logger.LogTrace("Entering to CreateS800_108DoublePipelineKdf.");

        try
        {
            Ckp_CkSp800_108KdfParams sp800KdfParams = MessagePack.MessagePackSerializer.Deserialize<Ckp_CkSp800_108KdfParams>(mechanism.MechanismParamMp, MessagepackBouncyHsmResolver.GetOptions());

            if (sp800KdfParams.AdditionalDerivedKeysCount > 0)
            {
                this.logger.LogError("Additional derived params is not supported for CKM_SP800_108_DOUBLE_PIPELINE_KDF mechanism.");
                throw new RpcPkcs11Exception(CKR.CKR_GENERAL_ERROR,
                    $"Additional derived params is not supported for CKM_SP800_108_DOUBLE_PIPELINE_KDF mechanism.");
            }

            CKM prfType = (CKM)sp800KdfParams.PrfType;
            if (MacUtils.TryGetPrf(prfType) == null)
            {
                this.logger.LogError("Invalid mechanism for prfType {PrfType} in CKM_SP800_108_DOUBLE_PIPELINE_KDF mechanism.", prfType);
                throw new RpcPkcs11Exception(CKR.CKR_MECHANISM_PARAM_INVALID,
                        $"Invalid mechanism for prfType {prfType} in CKM_SP800_108_DOUBLE_PIPELINE_KDF mechanism.");
            }

            IPrfDataParam[] prfParams = await PrfDataParamFactory.Create(sp800KdfParams.DataParams,
                this.hwServices,
                memorySession,
                p11Session,
                CKM.CKM_SP800_108_DOUBLE_PIPELINE_KDF,
                cancellationToken);

            return new Sp800_108DoublePipelineDeriveKeyGenerator(prfType,
                prfParams,
                this.loggerFactory.CreateLogger<Sp800_108DoublePipelineDeriveKeyGenerator>());
        }
        catch (RpcPkcs11Exception)
        {
            throw;
        }
        catch (Exception ex)
        {
            this.logger.LogError(ex, "Error during decode CreateS800_108DoublePipelineKdf.");
            throw new RpcPkcs11Exception(CKR.CKR_MECHANISM_PARAM_INVALID, $"Invalid parameter for mechanism {(CKM)mechanism.MechanismType}.", ex);
        }
    }

    private async Task<Sp800_108FeedbackDeriveKeyGenerator> CreateSp800_108FeedbackKdf(MechanismValue mechanism, IMemorySession memorySession, IP11Session p11Session, CancellationToken cancellationToken)
    {
        this.logger.LogTrace("Entering to CreateSp800_108FeedbackKdf.");

        try
        {
            Ckp_Ck800_108FeedbackKdfParams sp800FallbackKdfParams = MessagePack.MessagePackSerializer.Deserialize<Ckp_Ck800_108FeedbackKdfParams>(mechanism.MechanismParamMp, MessagepackBouncyHsmResolver.GetOptions());

            if (sp800FallbackKdfParams.AdditionalDerivedKeysCount > 0)
            {
                this.logger.LogError("Additional derived params is not supported for CKM_SP800_108_FEEDBACK_KDF mechanism.");
                throw new RpcPkcs11Exception(CKR.CKR_GENERAL_ERROR,
                    $"Additional derived params is not supported for CKM_SP800_108_FEEDBACK_KDF mechanism.");
            }

            CKM prfType = (CKM)sp800FallbackKdfParams.PrfType;
            if (MacUtils.TryGetPrf(prfType) == null)
            {
                this.logger.LogError("Invalid mechanism for prfType {PrfType} in CKM_SP800_108_FEEDBACK_KDF mechanism.", prfType);
                throw new RpcPkcs11Exception(CKR.CKR_MECHANISM_PARAM_INVALID,
                        $"Invalid mechanism for prfType {prfType} in CKM_SP800_108_FEEDBACK_KDF mechanism.");
            }

            IPrfDataParam[] prfParams = await PrfDataParamFactory.Create(sp800FallbackKdfParams.DataParams,
                this.hwServices,
                memorySession,
                p11Session,
                CKM.CKM_SP800_108_FEEDBACK_KDF,
                cancellationToken);

            return new Sp800_108FeedbackDeriveKeyGenerator(prfType,
                prfParams,
                sp800FallbackKdfParams.Iv,
                this.loggerFactory.CreateLogger<Sp800_108FeedbackDeriveKeyGenerator>());
        }
        catch (RpcPkcs11Exception)
        {
            throw;
        }
        catch (Exception ex)
        {
            this.logger.LogError(ex, "Error during decode CreateS800_108DoublePipelineKdf.");
            throw new RpcPkcs11Exception(CKR.CKR_MECHANISM_PARAM_INVALID, $"Invalid parameter for mechanism {(CKM)mechanism.MechanismType}.", ex);
        }
    }
}