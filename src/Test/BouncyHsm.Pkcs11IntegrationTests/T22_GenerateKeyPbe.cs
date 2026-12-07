using Net.Pkcs11Interop.Common;
using Net.Pkcs11Interop.HighLevelAPI;
using Net.Pkcs11Interop.HighLevelAPI.MechanismParams;
using System.Text;

namespace BouncyHsm.Pkcs11IntegrationTests;

[TestClass]
public class T22_GenerateKeyPbe
{
    public TestContext? TestContext
    {
        get;
        set;
    }

    [TestMethod]
    [DataRow(CKP.CKP_PKCS5_PBKD2_HMAC_SHA256, "passw", "c4267f01a23d8148e46fb5638196f01a", 1000, 32, "C0128DC5D53F8D8DE8F80BB1D7925EBDFC7D857234204CB27821EA570548288C")]
    [DataRow(CKP.CKP_PKCS5_PBKD2_HMAC_SHA256, "abc123", "c4445e3db348b33c5b11a46bddaf1008", 10000, 32, "1C4534C9D4BB59EC4D9CBCD0CDB2ECD3927A68A63C92A86FD584CB3F75592A0C")]
    [DataRow(CKP.CKP_PKCS5_PBKD2_HMAC_SHA256, "abc123", "c854d27a21449afe4a21d6ac524ceeb2759fd9756ca8e8aa7f8989d1f397377e", 10000, 16, "1C6451C5EA37A7308380BDE721EACFCA")]
    [DataRow(CKP.CKP_PKCS5_PBKD2_HMAC_SHA256, "secure!password", "c854d27a21449afe4a21d6ac524ceeb2759fd9756ca8e8aa7f8989d1f397377e", 16000, 16, "D5BD6C13CFB9BE997DA45AFB28920927")]
    [DataRow(CKP.CKP_PKCS5_PBKD2_HMAC_SHA1, "abc123", "c4445e3db348b33c5b11a46bddaf1008", 10000, 32, "E267D40420364580279A9D29060900D3C11E905BB059BBCBA69F51314145224B")]
    [DataRow(CKP.CKP_PKCS5_PBKD2_HMAC_SHA384, "abc123", "c4445e3db348b33c5b11a46bddaf1008", 10000, 32, "3BE71795634633CAB0DE3DF0190308194216840575E2D07B4B3137688B92916A")]
    [DataRow(CKP.CKP_PKCS5_PBKD2_HMAC_SHA512, "abc123", "c4445e3db348b33c5b11a46bddaf1008", 10000, 32, "3AF855455181CF068D4793D15859F8010A0744499D5D21FE67211C0947022640")]
    public void GenerateKey_Pbkdf2_Success(CKP prfFunction, string password, string saltHex, int iterations, int length, string exceptedBytesHex)
    {
        Pkcs11InteropFactories factories = new Pkcs11InteropFactories();
        using IPkcs11Library library = factories.Pkcs11LibraryFactory.LoadPkcs11Library(factories,
            AssemblyTestConstants.P11LibPath,
            AppType.SingleThreaded);

        List<ISlot> slots = library.GetSlotList(SlotsType.WithTokenPresent);
        ISlot slot = slots.SelectTestSlot();

        using ISession session = slot.OpenSession(SessionType.ReadWrite);
        session.Login(CKU.CKU_USER, AssemblyTestConstants.UserPin);

        string label = $"Seecret-{DateTime.UtcNow}-{Random.Shared.Next(100, 999)}";
        byte[] ckId = Utils.GetRandomBytes(32, true);

        List<IObjectAttribute> keyAttributes = new List<IObjectAttribute>()
        {
            factories.ObjectAttributeFactory.Create(CKA.CKA_CLASS, CKO.CKO_SECRET_KEY),
            factories.ObjectAttributeFactory.Create(CKA.CKA_KEY_TYPE, CKK.CKK_GENERIC_SECRET),

            factories.ObjectAttributeFactory.Create(CKA.CKA_TOKEN, false),
            factories.ObjectAttributeFactory.Create(CKA.CKA_PRIVATE, true),
            factories.ObjectAttributeFactory.Create(CKA.CKA_LABEL, label),
            factories.ObjectAttributeFactory.Create(CKA.CKA_ID, ckId),
            factories.ObjectAttributeFactory.Create(CKA.CKA_ENCRYPT, true),
            factories.ObjectAttributeFactory.Create(CKA.CKA_VERIFY, true),
            factories.ObjectAttributeFactory.Create(CKA.CKA_SENSITIVE, false),
            factories.ObjectAttributeFactory.Create(CKA.CKA_EXTRACTABLE, true),
            factories.ObjectAttributeFactory.Create(CKA.CKA_DESTROYABLE, true),
            factories.ObjectAttributeFactory.Create(CKA.CKA_VALUE_LEN, (uint)length),
        };

        using ICkPkcs5Pbkd2Params2 pkcs5bkd2Params = factories.MechanismParamsFactory.CreateCkPkcs5Pbkd2Params2(
            (ulong)CKZ.CKZ_SALT_SPECIFIED,
            Convert.FromHexString(saltHex),
            (ulong)iterations,
            (ulong)prfFunction,
            null,
            Encoding.UTF8.GetBytes(password));

        using IMechanism mechanism = factories.MechanismFactory.Create(CKM.CKM_PKCS5_PBKD2, pkcs5bkd2Params);

        IObjectHandle handle = session.GenerateKey(mechanism, keyAttributes);
        this.TestContext?.WriteLine("Object created");

        List<IObjectAttribute> attributes = session.GetAttributeValue(handle, new List<CKA>()
        {
            CKA.CKA_VALUE
        });

        Assert.AreEqual(exceptedBytesHex, Convert.ToHexString(attributes[0].GetValueAsByteArray()), true);
        session.DestroyObject(handle);
    }

    [TestMethod]
    [DataRow(CKP.CKP_PKCS5_PBKD2_HMAC_SHA1, 12)]
    [DataRow(CKP.CKP_PKCS5_PBKD2_HMAC_SHA224, 12)]
    [DataRow(CKP.CKP_PKCS5_PBKD2_HMAC_SHA256, 12)]
    [DataRow(CKP.CKP_PKCS5_PBKD2_HMAC_SHA384, 12)]
    [DataRow(CKP.CKP_PKCS5_PBKD2_HMAC_SHA512, 12)]
    [DataRow(CKP.CKP_PKCS5_PBKD2_HMAC_SHA512_224, 12)]
    [DataRow(CKP.CKP_PKCS5_PBKD2_HMAC_SHA512_256, 12)]
    [DataRow(CKP.CKP_PKCS5_PBKD2_HMAC_SHA512, 0)]
    [DataRow(CKP.CKP_PKCS5_PBKD2_HMAC_SHA512, 64)]
    [DataRow(CKP.CKP_PKCS5_PBKD2_HMAC_SHA512, 256)]
    [DataRow(CKP.CKP_PKCS5_PBKD2_HMAC_SHA512, 512)]
    public void GenerateKey_Pbkdf2AllPrfs_Success(CKP prfFunction, int saltLength)
    {
        Pkcs11InteropFactories factories = new Pkcs11InteropFactories();
        using IPkcs11Library library = factories.Pkcs11LibraryFactory.LoadPkcs11Library(factories,
            AssemblyTestConstants.P11LibPath,
            AppType.SingleThreaded);

        List<ISlot> slots = library.GetSlotList(SlotsType.WithTokenPresent);
        ISlot slot = slots.SelectTestSlot();

        using ISession session = slot.OpenSession(SessionType.ReadWrite);
        session.Login(CKU.CKU_USER, AssemblyTestConstants.UserPin);

        string label = $"Seecret-{DateTime.UtcNow}-{Random.Shared.Next(100, 999)}";
        byte[] ckId = Utils.GetRandomBytes(32, true);

        List<IObjectAttribute> keyAttributes = new List<IObjectAttribute>()
        {
            factories.ObjectAttributeFactory.Create(CKA.CKA_CLASS, CKO.CKO_SECRET_KEY),
            factories.ObjectAttributeFactory.Create(CKA.CKA_KEY_TYPE, CKK.CKK_GENERIC_SECRET),

            factories.ObjectAttributeFactory.Create(CKA.CKA_TOKEN, false),
            factories.ObjectAttributeFactory.Create(CKA.CKA_PRIVATE, true),
            factories.ObjectAttributeFactory.Create(CKA.CKA_LABEL, label),
            factories.ObjectAttributeFactory.Create(CKA.CKA_ID, ckId),
            factories.ObjectAttributeFactory.Create(CKA.CKA_ENCRYPT, true),
            factories.ObjectAttributeFactory.Create(CKA.CKA_VERIFY, true),
            factories.ObjectAttributeFactory.Create(CKA.CKA_SENSITIVE, false),
            factories.ObjectAttributeFactory.Create(CKA.CKA_EXTRACTABLE, true),
            factories.ObjectAttributeFactory.Create(CKA.CKA_DESTROYABLE, true),
            factories.ObjectAttributeFactory.Create(CKA.CKA_VALUE_LEN, (uint)32),
        };

        using ICkPkcs5Pbkd2Params2 pkcs5bkd2Params = factories.MechanismParamsFactory.CreateCkPkcs5Pbkd2Params2(
            (ulong)CKZ.CKZ_SALT_SPECIFIED,
            Utils.GetRandomBytes(saltLength, true),
            (ulong)1200,
            (ulong)prfFunction,
            null,
            "Hello, world!"u8.ToArray());

        using IMechanism mechanism = factories.MechanismFactory.Create(CKM.CKM_PKCS5_PBKD2, pkcs5bkd2Params);

        IObjectHandle handle = session.GenerateKey(mechanism, keyAttributes);

        session.DestroyObject(handle);
    }
}