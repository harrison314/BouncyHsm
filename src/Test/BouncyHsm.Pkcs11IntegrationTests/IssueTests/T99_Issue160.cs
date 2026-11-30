using Net.Pkcs11Interop.Common;
using Net.Pkcs11Interop.HighLevelAPI;

namespace BouncyHsm.Pkcs11IntegrationTests.IssueTests;

[TestClass]
[TestCategory(IssueTestConstants.Cathegory)]
public class T99_Issue160
{
    public TestContext? TestContext
    {
        get;
        set;
    }

    [TestMethod]
    [DataRow(CKM.CKM_EXTRACT_KEY_FROM_KEY, true, "null", true)]
    [DataRow(CKM.CKM_XOR_BASE_AND_DATA, true, "null", true)]
    [DataRow(CKM.CKM_CONCATENATE_BASE_AND_DATA, true, "null", true)]
    [DataRow(CKM.CKM_CONCATENATE_DATA_AND_BASE, true, "null", true)]
    [DataRow(CKM.CKM_EXTRACT_KEY_FROM_KEY, true, "true", true)]
    [DataRow(CKM.CKM_XOR_BASE_AND_DATA, true, "true", true)]
    [DataRow(CKM.CKM_CONCATENATE_BASE_AND_DATA, true, "true", true)]
    [DataRow(CKM.CKM_CONCATENATE_DATA_AND_BASE, true, "true", true)]
    [DataRow(CKM.CKM_EXTRACT_KEY_FROM_KEY, true, "false", true)]
    [DataRow(CKM.CKM_XOR_BASE_AND_DATA, true, "false", true)]
    [DataRow(CKM.CKM_CONCATENATE_BASE_AND_DATA, true, "false", true)]
    [DataRow(CKM.CKM_CONCATENATE_DATA_AND_BASE, true, "false", true)]
    [DataRow(CKM.CKM_EXTRACT_KEY_FROM_KEY, false, "null", false)]
    [DataRow(CKM.CKM_XOR_BASE_AND_DATA, false, "null", false)]
    [DataRow(CKM.CKM_CONCATENATE_BASE_AND_DATA, false, "null", false)]
    [DataRow(CKM.CKM_CONCATENATE_DATA_AND_BASE, false, "null", false)]
    [DataRow(CKM.CKM_EXTRACT_KEY_FROM_KEY, false, "true", true)]
    [DataRow(CKM.CKM_XOR_BASE_AND_DATA, false, "true", true)]
    [DataRow(CKM.CKM_CONCATENATE_BASE_AND_DATA, false, "true", true)]
    [DataRow(CKM.CKM_CONCATENATE_DATA_AND_BASE, false, "true", true)]
    [DataRow(CKM.CKM_EXTRACT_KEY_FROM_KEY, false, "false", false)]
    [DataRow(CKM.CKM_XOR_BASE_AND_DATA, false, "false", false)]
    [DataRow(CKM.CKM_CONCATENATE_BASE_AND_DATA, false, "false", false)]
    [DataRow(CKM.CKM_CONCATENATE_DATA_AND_BASE, false, "false", false)]
    public void DeriveKey_ProtectionInheritedFromBaseKeySensitive_Success(CKM mechanismType, bool baseKeySensitive, string derivedKeySensitiveTemplate, bool derivedKeySensitive)
    {
        Pkcs11InteropFactories factories = new Pkcs11InteropFactories();
        using IPkcs11Library library = factories.Pkcs11LibraryFactory.LoadPkcs11Library(factories,
            AssemblyTestConstants.P11LibPath,
            AppType.SingleThreaded);

        List<ISlot> slots = library.GetSlotList(SlotsType.WithTokenPresent);
        ISlot slot = slots.SelectTestSlot();

        using ISession session = slot.OpenSession(SessionType.ReadWrite);
        session.Login(CKU.CKU_USER, AssemblyTestConstants.UserPin);

        byte[] secret = Convert.FromHexString("3C9107E45AD2681FB34E961FC77D02AF");
        IObjectHandle baseKey = session.CreateObject(new List<IObjectAttribute>()
        {
            factories.ObjectAttributeFactory.Create(CKA.CKA_CLASS, CKO.CKO_SECRET_KEY),
            factories.ObjectAttributeFactory.Create(CKA.CKA_KEY_TYPE, CKK.CKK_GENERIC_SECRET),
            factories.ObjectAttributeFactory.Create(CKA.CKA_TOKEN, false),
            factories.ObjectAttributeFactory.Create(CKA.CKA_PRIVATE, false),
            factories.ObjectAttributeFactory.Create(CKA.CKA_DERIVE, true),
            factories.ObjectAttributeFactory.Create(CKA.CKA_SENSITIVE, baseKeySensitive),
            factories.ObjectAttributeFactory.Create(CKA.CKA_EXTRACTABLE, false),
            factories.ObjectAttributeFactory.Create(CKA.CKA_VALUE, secret),
        });

        byte[] mechanismData = mechanismType == CKM.CKM_XOR_BASE_AND_DATA
            ? new byte[secret.Length]
            : Convert.FromHexString("DEADBEEF");
        using Net.Pkcs11Interop.HighLevelAPI.MechanismParams.ICkExtractParams extractParams =
            factories.MechanismParamsFactory.CreateCkExtractParams(0U);
        using Net.Pkcs11Interop.HighLevelAPI.MechanismParams.ICkKeyDerivationStringData dataParams =
            factories.MechanismParamsFactory.CreateCkKeyDerivationStringData(mechanismData);

        using IMechanism mechanism = mechanismType == CKM.CKM_EXTRACT_KEY_FROM_KEY
            ? factories.MechanismFactory.Create(mechanismType, extractParams)
            : factories.MechanismFactory.Create(mechanismType, dataParams);

        uint derivedKeyLength = mechanismType is CKM.CKM_CONCATENATE_BASE_AND_DATA or CKM.CKM_CONCATENATE_DATA_AND_BASE
            ? (uint)(secret.Length + mechanismData.Length)
            : (uint)secret.Length;

        List<IObjectAttribute> derivedKeyAttrs = new List<IObjectAttribute>()
        {
            factories.ObjectAttributeFactory.Create(CKA.CKA_CLASS, CKO.CKO_SECRET_KEY),
            factories.ObjectAttributeFactory.Create(CKA.CKA_KEY_TYPE, CKK.CKK_GENERIC_SECRET),
            factories.ObjectAttributeFactory.Create(CKA.CKA_TOKEN, false),
            factories.ObjectAttributeFactory.Create(CKA.CKA_PRIVATE, false),
            factories.ObjectAttributeFactory.Create(CKA.CKA_VALUE_LEN, derivedKeyLength),
            factories.ObjectAttributeFactory.Create(CKA.CKA_EXTRACTABLE, true),
        };

        if (derivedKeySensitiveTemplate == "null")
        {
            // No in template
        }
        else if (derivedKeySensitiveTemplate == "true")
        {
            derivedKeyAttrs.Add(factories.ObjectAttributeFactory.Create(CKA.CKA_SENSITIVE, true));
        }
        else if (derivedKeySensitiveTemplate == "false")
        {
            derivedKeyAttrs.Add(factories.ObjectAttributeFactory.Create(CKA.CKA_SENSITIVE, false));
        }
        else
        {
            throw new InvalidOperationException($"Invalid value of derivedKeySensitiveTemplate {derivedKeySensitiveTemplate}.");
        }

        IObjectHandle derivedKey = session.DeriveKey(mechanism, baseKey, derivedKeyAttrs);

        List<IObjectAttribute> protectionAttributes = session.GetAttributeValue(derivedKey, new List<CKA>()
        {
            CKA.CKA_SENSITIVE,
            CKA.CKA_ALWAYS_SENSITIVE,
        });

        Assert.AreEqual(derivedKeySensitive, protectionAttributes[0].GetValueAsBool(), $"{mechanismType}: derived key must be sensitive={derivedKeySensitive}.");

        session.DestroyObject(derivedKey);
        session.DestroyObject(baseKey);
    }

    [TestMethod]
    [DataRow(CKM.CKM_EXTRACT_KEY_FROM_KEY, true, "null", false)]
    [DataRow(CKM.CKM_XOR_BASE_AND_DATA, true, "null", false)]
    [DataRow(CKM.CKM_CONCATENATE_BASE_AND_DATA, true, "null", false)]
    [DataRow(CKM.CKM_CONCATENATE_DATA_AND_BASE, true, "null", false)]
    [DataRow(CKM.CKM_EXTRACT_KEY_FROM_KEY, true, "true", true)]
    [DataRow(CKM.CKM_XOR_BASE_AND_DATA, true, "true", true)]
    [DataRow(CKM.CKM_CONCATENATE_BASE_AND_DATA, true, "true", true)]
    [DataRow(CKM.CKM_CONCATENATE_DATA_AND_BASE, true, "true", true)]
    [DataRow(CKM.CKM_EXTRACT_KEY_FROM_KEY, true, "false", false)]
    [DataRow(CKM.CKM_XOR_BASE_AND_DATA, true, "false", false)]
    [DataRow(CKM.CKM_CONCATENATE_BASE_AND_DATA, true, "false", false)]
    [DataRow(CKM.CKM_CONCATENATE_DATA_AND_BASE, true, "false", false)]
    [DataRow(CKM.CKM_EXTRACT_KEY_FROM_KEY, false, "null", false)]
    [DataRow(CKM.CKM_XOR_BASE_AND_DATA, false, "null", false)]
    [DataRow(CKM.CKM_CONCATENATE_BASE_AND_DATA, false, "null", false)]
    [DataRow(CKM.CKM_CONCATENATE_DATA_AND_BASE, false, "null", false)]
    [DataRow(CKM.CKM_EXTRACT_KEY_FROM_KEY, false, "true", false)]
    [DataRow(CKM.CKM_XOR_BASE_AND_DATA, false, "true", false)]
    [DataRow(CKM.CKM_CONCATENATE_BASE_AND_DATA, false, "true", false)]
    [DataRow(CKM.CKM_CONCATENATE_DATA_AND_BASE, false, "true", false)]
    [DataRow(CKM.CKM_EXTRACT_KEY_FROM_KEY, false, "false", false)]
    [DataRow(CKM.CKM_XOR_BASE_AND_DATA, false, "false", false)]
    [DataRow(CKM.CKM_CONCATENATE_BASE_AND_DATA, false, "false", false)]
    [DataRow(CKM.CKM_CONCATENATE_DATA_AND_BASE, false, "false", false)]
    public void DeriveKey_ProtectionInheritedFromBaseKeyExtractable_Success(CKM mechanismType, bool baseKeyExtractable, string derivedKeyExtractableTemplate, bool derivedKeyExtractable)
    {
        Pkcs11InteropFactories factories = new Pkcs11InteropFactories();
        using IPkcs11Library library = factories.Pkcs11LibraryFactory.LoadPkcs11Library(factories,
            AssemblyTestConstants.P11LibPath,
            AppType.SingleThreaded);

        List<ISlot> slots = library.GetSlotList(SlotsType.WithTokenPresent);
        ISlot slot = slots.SelectTestSlot();

        using ISession session = slot.OpenSession(SessionType.ReadWrite);
        session.Login(CKU.CKU_USER, AssemblyTestConstants.UserPin);

        byte[] secret = Convert.FromHexString("3C9107E45AD2681FB34E961FC77D02AF");
        IObjectHandle baseKey = session.CreateObject(new List<IObjectAttribute>()
        {
            factories.ObjectAttributeFactory.Create(CKA.CKA_CLASS, CKO.CKO_SECRET_KEY),
            factories.ObjectAttributeFactory.Create(CKA.CKA_KEY_TYPE, CKK.CKK_GENERIC_SECRET),
            factories.ObjectAttributeFactory.Create(CKA.CKA_TOKEN, false),
            factories.ObjectAttributeFactory.Create(CKA.CKA_PRIVATE, false),
            factories.ObjectAttributeFactory.Create(CKA.CKA_DERIVE, true),
            factories.ObjectAttributeFactory.Create(CKA.CKA_SENSITIVE, true),
            factories.ObjectAttributeFactory.Create(CKA.CKA_EXTRACTABLE, baseKeyExtractable),
            factories.ObjectAttributeFactory.Create(CKA.CKA_VALUE, secret),
        });

        byte[] mechanismData = mechanismType == CKM.CKM_XOR_BASE_AND_DATA
            ? new byte[secret.Length]
            : Convert.FromHexString("DEADBEEF");
        using Net.Pkcs11Interop.HighLevelAPI.MechanismParams.ICkExtractParams extractParams =
            factories.MechanismParamsFactory.CreateCkExtractParams(0U);
        using Net.Pkcs11Interop.HighLevelAPI.MechanismParams.ICkKeyDerivationStringData dataParams =
            factories.MechanismParamsFactory.CreateCkKeyDerivationStringData(mechanismData);

        using IMechanism mechanism = mechanismType == CKM.CKM_EXTRACT_KEY_FROM_KEY
            ? factories.MechanismFactory.Create(mechanismType, extractParams)
            : factories.MechanismFactory.Create(mechanismType, dataParams);

        uint derivedKeyLength = mechanismType is CKM.CKM_CONCATENATE_BASE_AND_DATA or CKM.CKM_CONCATENATE_DATA_AND_BASE
            ? (uint)(secret.Length + mechanismData.Length)
            : (uint)secret.Length;

        List<IObjectAttribute> derivedKeyAttrs = new List<IObjectAttribute>()
        {
            factories.ObjectAttributeFactory.Create(CKA.CKA_CLASS, CKO.CKO_SECRET_KEY),
            factories.ObjectAttributeFactory.Create(CKA.CKA_KEY_TYPE, CKK.CKK_GENERIC_SECRET),
            factories.ObjectAttributeFactory.Create(CKA.CKA_TOKEN, false),
            factories.ObjectAttributeFactory.Create(CKA.CKA_PRIVATE, false),
            factories.ObjectAttributeFactory.Create(CKA.CKA_VALUE_LEN, derivedKeyLength),
            factories.ObjectAttributeFactory.Create(CKA.CKA_SENSITIVE, true),
        };

        if (derivedKeyExtractableTemplate == "null")
        {
            // No in template
        }
        else if (derivedKeyExtractableTemplate == "true")
        {
            derivedKeyAttrs.Add(factories.ObjectAttributeFactory.Create(CKA.CKA_EXTRACTABLE, true));
        }
        else if (derivedKeyExtractableTemplate == "false")
        {
            derivedKeyAttrs.Add(factories.ObjectAttributeFactory.Create(CKA.CKA_EXTRACTABLE, false));
        }
        else
        {
            throw new InvalidOperationException($"Invalid value of derivedKeySensitiveTemplate {derivedKeyExtractableTemplate}.");
        }

        IObjectHandle derivedKey = session.DeriveKey(mechanism, baseKey, derivedKeyAttrs);

        List<IObjectAttribute> protectionAttributes = session.GetAttributeValue(derivedKey, new List<CKA>()
        {
            CKA.CKA_EXTRACTABLE,
            CKA.CKA_NEVER_EXTRACTABLE,
        });

        Assert.AreEqual(derivedKeyExtractable, protectionAttributes[0].GetValueAsBool(), $"{mechanismType}: derived key must be extractable={derivedKeyExtractable}.");

        session.DestroyObject(derivedKey);
        session.DestroyObject(baseKey);
    }
}
