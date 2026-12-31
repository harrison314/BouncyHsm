using BouncyHsm.Core.Services.Contracts;
using BouncyHsm.Core.Services.Contracts.Entities;
using BouncyHsm.Core.Services.Contracts.Generators;
using BouncyHsm.Core.Services.Contracts.Generators.PrfDataParams;
using BouncyHsm.Core.Services.Contracts.P11;
using Microsoft.Extensions.Logging.Abstractions;
using Org.BouncyCastle.Security;

namespace BouncyHsm.Core.Tests.Services.Contracts.Generators;

[TestClass]
public class DeriveKeyNeverExtractableTests
{
    [TestMethod]
    [DataRow(false, false, true)]
    // The derived key holds the bytes of the base key, so it stays unextractable.
    [DataRow(false, true, true)]
    [DataRow(true, false, false)]
    public void XorBaseAndData_SetsNeverExtractable(bool baseExtractable, bool derivedExtractable, bool expected)
    {
        XorBaseAndDataDeriveKeyGenerator generator = new XorBaseAndDataDeriveKeyGenerator(new byte[32], new NullLogger<XorBaseAndDataDeriveKeyGenerator>());

        AssertNeverExtractable(generator, CKK.CKK_GENERIC_SECRET, baseExtractable, derivedExtractable, expected);
    }

    [TestMethod]
    [DataRow(false, false, true)]
    [DataRow(false, true, false)]
    [DataRow(true, false, false)]
    public void AesEcbEncryptData_SetsNeverExtractable(bool baseExtractable, bool derivedExtractable, bool expected)
    {
        AesDeriveKeyGenerator generator = new AesDeriveKeyGenerator(CipherUtilities.GetCipher("AES/ECB/NOPADDING"),
            CKM.CKM_AES_ECB_ENCRYPT_DATA,
            new byte[32],
            null,
            new NullLogger<AesDeriveKeyGenerator>());

        AssertNeverExtractable(generator, CKK.CKK_AES, baseExtractable, derivedExtractable, expected);
    }

    [TestMethod]
    [DataRow(false, false, true)]
    [DataRow(false, true, false)]
    [DataRow(true, false, false)]
    public void Sp800_108Counter_SetsNeverExtractable(bool baseExtractable, bool derivedExtractable, bool expected)
    {
        IPrfDataParam[] dataParams = new IPrfDataParam[] { new IterationVariablePrfDataParam(false, 32) };
        Sp800_108CounterDeriveKeyGenerator generator = new Sp800_108CounterDeriveKeyGenerator(CKM.CKM_SHA256_HMAC,
            dataParams,
            new NullLogger<Sp800_108CounterDeriveKeyGenerator>());

        AssertNeverExtractable(generator, CKK.CKK_GENERIC_SECRET, baseExtractable, derivedExtractable, expected);
    }

    private static void AssertNeverExtractable(IDeriveKeyGenerator generator, CKK keyType, bool baseExtractable, bool derivedExtractable, bool expected)
    {
        SecretKeyObject baseKey = StorageObjectFactory.CreateSecret(CreateTemplate(keyType, baseExtractable));
        baseKey.SetSecret(new byte[32]);
        baseKey.CkaDerive = true;
        baseKey.CkaExtractable = baseExtractable;
        baseKey.CkaNewerExtractable = !baseExtractable;

        generator.Init(CreateTemplate(keyType, derivedExtractable));
        SecretKeyObject key = generator.Generate(baseKey);
        key.ReComputeAttributes();

        Assert.AreEqual(expected, key.CkaNewerExtractable);
    }

    private static Dictionary<CKA, IAttributeValue> CreateTemplate(CKK keyType, bool extractable)
    {
        return new Dictionary<CKA, IAttributeValue>()
        {
            {CKA.CKA_KEY_TYPE, AttributeValue.Create((uint)keyType) },
            {CKA.CKA_VALUE_LEN, AttributeValue.Create(32u) },
            {CKA.CKA_EXTRACTABLE, AttributeValue.Create(extractable) }
        };
    }
}
