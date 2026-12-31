using BouncyHsm.Core.Services.Contracts;
using BouncyHsm.Core.Services.Contracts.Entities;
using BouncyHsm.Core.Services.Contracts.P11;
using BouncyHsm.Core.UseCases.Contracts;
using LiteDB;
using Microsoft.Extensions.DependencyInjection;

namespace BouncyHsm.Infrastructure.Tests.Storage.LiteDbFile;

[TestClass]
public class Database160CompatibilityTests
{
    private const string FixtureFile = "BouncyHsm_1.6.0.zip";
    private const uint SlotId = 1;
    private const string UserPin = "123456";
    private const string SoPin = "12345678";

    private static readonly string[] AllObjects = new string[]
    {
        "177ff1e5-469c-484e-a1e4-9c25adb42459 CKO_PRIVATE_KEY TestEd 546573744564 CKK_EC_EDWARDS private",
        "49016403-9dea-473c-97c4-9132615d3526 CKO_SECRET_KEY AES 414553 CKK_AES private",
        "5a7cf3f3-24eb-467d-bb34-f9e0c5146d85 CKO_PUBLIC_KEY TestX25519 54657374583235353139 CKK_EC_MONTGOMERY public",
        "5c01198b-607e-4149-8ab6-db5bda505bfa CKO_PUBLIC_KEY testRSA 74657374527361 CKK_RSA public",
        "86c01bb5-91e4-4bb9-82f7-34b1a7bc3eba CKO_PRIVATE_KEY testRSA 74657374527361 CKK_RSA private",
        "87d14ceb-2679-404b-995f-270efb0082bd CKO_SECRET_KEY Secret 536563726574 CKK_GENERIC_SECRET private",
        "9257cc8b-21d2-44cc-a539-e611057eda6d CKO_PUBLIC_KEY TestEd 546573744564 CKK_EC_EDWARDS public",
        "983b5f3d-f412-42d4-b5f3-c75101bb927e CKO_PRIVATE_KEY testEc 746573744563 CKK_ECDSA private",
        "b13c9063-99f8-4153-9235-0f7f22d754c5 CKO_PRIVATE_KEY TestX25519 54657374583235353139 CKK_EC_MONTGOMERY private",
        "b5876496-3c74-4897-9766-135d74c22be5 CKO_PUBLIC_KEY testEc 746573744563 CKK_ECDSA public"
    };

    private static readonly Guid AesKeyId = Guid.Parse("49016403-9dea-473c-97c4-9132615d3526");
    private static readonly Guid RsaPrivateKeyId = Guid.Parse("86c01bb5-91e4-4bb9-82f7-34b1a7bc3eba");

    [TestMethod]
    public void Fixture_RawFile_IsVersion160()
    {
        using OldDatabase database = OldDatabase.Extract(FixtureFile);
        using LiteDatabase liteDatabase = new LiteDatabase(new ConnectionString()
        {
            Filename = database.FilePath,
            ReadOnly = true
        });

        string[] versions = liteDatabase.GetCollection("VersionModel").FindAll().Select(t => t["_id"].AsString).ToArray();
        BsonDocument slot = liteDatabase.GetCollection("SlotModel").FindAll().Single();

        CollectionAssert.AreEqual(new string[] { "1.6.0.0" }, versions);
        Assert.IsTrue(slot.ContainsKey("IsUnplugged"));
        Assert.IsFalse(slot.ContainsKey("IsPlugged"));
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task GetSlots_OldDatabase_KeepsSettings(bool migrated)
    {
        using OldDatabase database = OldDatabase.Extract(FixtureFile);
        using ServiceProvider provider = await Open(database, migrated);
        IPersistentRepository repository = provider.GetRequiredService<IPersistentRepository>();

        SlotEntity slot = (await repository.GetSlots(new GetSlotSpecification(false), default)).Single();

        Assert.AreEqual(SlotId, slot.SlotId);
        Assert.AreEqual("TestSlot", slot.Description);
        Assert.IsTrue(slot.IsHwDevice);
        Assert.IsFalse(slot.IsRemovableDevice);
        Assert.AreEqual("TestToken", slot.Token.Label);
        Assert.AreEqual("565DDA2BAFEB8DAC", slot.Token.SerialNumber);
        Assert.IsTrue(slot.Token.SimulateHwRng);
        Assert.IsTrue(slot.Token.SimulateHwMechanism);
        Assert.IsFalse(slot.Token.SimulateQualifiedArea);
        Assert.IsFalse(slot.Token.SimulateProtectedAuthPath);
        Assert.AreEqual(SpeedMode.WithoutRestriction, slot.Token.SpeedMode);
    }

    [TestMethod]
    public async Task Migrate_OldDatabase_PlugsSlotIn()
    {
        using OldDatabase database = OldDatabase.Extract(FixtureFile);
        using ServiceProvider provider = await Open(database, true);
        IPersistentRepository repository = provider.GetRequiredService<IPersistentRepository>();

        SlotEntity? slot = await repository.GetSlot(SlotId, default);

        Assert.IsNotNull(slot);
        Assert.IsTrue(slot.IsPlugged);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task ValidatePin_OldDatabase_Success(bool migrated)
    {
        using OldDatabase database = OldDatabase.Extract(FixtureFile);
        using ServiceProvider provider = await Open(database, migrated);
        IPersistentRepository repository = provider.GetRequiredService<IPersistentRepository>();
        SlotEntity slot = await GetSlot(repository);

        Assert.IsTrue(await repository.ValidatePin(slot, CKU.CKU_USER, UserPin, null, default));
        Assert.IsTrue(await repository.ValidatePin(slot, CKU.CKU_SO, SoPin, null, default));
        Assert.IsFalse(await repository.ValidatePin(slot, CKU.CKU_USER, SoPin, null, default));
        Assert.IsFalse(await repository.ValidatePin(slot, CKU.CKU_CONTEXT_SPECIFIC, UserPin, null, default));
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task FindObjects_OldDatabase_LoadsAllObjects(bool migrated)
    {
        using OldDatabase database = OldDatabase.Extract(FixtureFile);
        using ServiceProvider provider = await Open(database, migrated);
        IPersistentRepository repository = provider.GetRequiredService<IPersistentRepository>();

        IReadOnlyList<StorageObject> found = await FindAll(repository, true);
        List<string> loaded = new List<string>();
        foreach (StorageObject storageObject in found)
        {
            StorageObject? loadedObject = await repository.TryLoadObject(SlotId, storageObject.Id, default);
            Assert.IsNotNull(loadedObject);
            loaded.Add(Describe(loadedObject));
        }

        CollectionAssert.AreEqual(AllObjects, Describe(found), "FindObjects");
        CollectionAssert.AreEqual(AllObjects, loaded.Order(StringComparer.Ordinal).ToArray(), "TryLoadObject");
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task FindObjects_NotLogged_OnlyPublicObjects(bool migrated)
    {
        using OldDatabase database = OldDatabase.Extract(FixtureFile);
        using ServiceProvider provider = await Open(database, migrated);
        IPersistentRepository repository = provider.GetRequiredService<IPersistentRepository>();

        string[] expected = AllObjects.Where(t => t.EndsWith(" public", StringComparison.Ordinal)).ToArray();

        CollectionAssert.AreEqual(expected, Describe(await FindAll(repository, false)));
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task FindObjects_ByLabel_Success(bool migrated)
    {
        using OldDatabase database = OldDatabase.Extract(FixtureFile);
        using ServiceProvider provider = await Open(database, migrated);
        IPersistentRepository repository = provider.GetRequiredService<IPersistentRepository>();

        foreach (IGrouping<string, StorageObject> group in (await FindAll(repository, true)).GroupBy(t => t.CkaLabel))
        {
            IReadOnlyList<StorageObject> found = await Find(repository, CKA.CKA_LABEL, AttributeValue.Create(group.Key));

            CollectionAssert.AreEqual(Describe(group.ToList()), Describe(found), $"Label {group.Key}");
        }
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task FindObjects_ById_Success(bool migrated)
    {
        using OldDatabase database = OldDatabase.Extract(FixtureFile);
        using ServiceProvider provider = await Open(database, migrated);
        IPersistentRepository repository = provider.GetRequiredService<IPersistentRepository>();

        foreach (IGrouping<string, StorageObject> group in (await FindAll(repository, true)).GroupBy(GetIdHex))
        {
            IReadOnlyList<StorageObject> found = await Find(repository, CKA.CKA_ID, AttributeValue.Create(Convert.FromHexString(group.Key)));

            CollectionAssert.AreEqual(Describe(group.ToList()), Describe(found), $"CKA_ID {group.Key}");
        }
    }

    [TestMethod]
    public async Task Migrate_OldDatabase_KeepsStoredValues()
    {
        using OldDatabase database = OldDatabase.Extract(FixtureFile);
        Dictionary<Guid, StorageObjectMemento> before;
        using (ServiceProvider provider = database.Open())
        {
            before = (await FindAll(provider.GetRequiredService<IPersistentRepository>(), true)).ToDictionary(t => t.Id, t => t.ToMemento());
        }

        using ServiceProvider migratedProvider = await Open(database, true);
        IReadOnlyList<StorageObject> after = await FindAll(migratedProvider.GetRequiredService<IPersistentRepository>(), true);

        Assert.HasCount(before.Count, after);
        foreach (StorageObject storageObject in after)
        {
            StorageObjectMemento memento = storageObject.ToMemento();
            foreach ((CKA attribute, IAttributeValue value) in before[storageObject.Id].Values)
            {
                Assert.IsTrue(memento.Values.TryGetValue(attribute, out IAttributeValue? newValue) && value.Equals(newValue),
                    $"{attribute} of {storageObject.CkaLabel} ({storageObject.CkaClass})");
            }
        }
    }

    [TestMethod]
    public async Task Migrate_CalledTwice_Success()
    {
        using OldDatabase database = OldDatabase.Extract(FixtureFile);
        using ServiceProvider provider = database.Open();
        IMigrationFacade migration = provider.GetRequiredService<IMigrationFacade>();

        foreach (string run in new string[] { "First run", "Second run" })
        {
            DomainResult<MigrationResult> result = await migration.Migrate(new MigrationRequest(), default);

            MigrationResult migrationResult = result.AssertOkValue();
            Assert.AreEqual(AllObjects.Length, migrationResult.SucceededObjects, run);
            Assert.AreEqual(0, migrationResult.FailedObjects, run);
            CollectionAssert.AreEqual(AllObjects, Describe(await FindAll(provider.GetRequiredService<IPersistentRepository>(), true)), run);
        }
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task UpdateObject_Reopen_KeepsChange(bool migrated)
    {
        using OldDatabase database = OldDatabase.Extract(FixtureFile);
        using (ServiceProvider provider = await Open(database, migrated))
        {
            IPersistentRepository repository = provider.GetRequiredService<IPersistentRepository>();
            StorageObject? aesKey = await repository.TryLoadObject(SlotId, AesKeyId, default);
            Assert.IsNotNull(aesKey);

            aesKey.CkaLabel = "AES renamed";
            await repository.UpdateObject(SlotId, aesKey, default);
        }

        using ServiceProvider reopened = database.Open();
        IPersistentRepository reopenedRepository = reopened.GetRequiredService<IPersistentRepository>();

        IReadOnlyList<StorageObject> byNewLabel = await Find(reopenedRepository, CKA.CKA_LABEL, AttributeValue.Create("AES renamed"));
        IReadOnlyList<StorageObject> byOldLabel = await Find(reopenedRepository, CKA.CKA_LABEL, AttributeValue.Create("AES"));

        Assert.AreEqual(AesKeyId, byNewLabel.Single().Id);
        Assert.IsEmpty(byOldLabel);
        Assert.HasCount(AllObjects.Length, await FindAll(reopenedRepository, true));
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task DestroyObject_Reopen_ObjectRemoved(bool migrated)
    {
        using OldDatabase database = OldDatabase.Extract(FixtureFile);
        using (ServiceProvider provider = await Open(database, migrated))
        {
            IPersistentRepository repository = provider.GetRequiredService<IPersistentRepository>();
            StorageObject? rsaKey = await repository.TryLoadObject(SlotId, RsaPrivateKeyId, default);
            Assert.IsNotNull(rsaKey);

            await repository.DestroyObject(SlotId, rsaKey, default);
        }

        using ServiceProvider reopened = database.Open();
        IPersistentRepository reopenedRepository = reopened.GetRequiredService<IPersistentRepository>();

        string[] expected = AllObjects.Where(t => !t.StartsWith(RsaPrivateKeyId.ToString(), StringComparison.Ordinal)).ToArray();
        CollectionAssert.AreEqual(expected, Describe(await FindAll(reopenedRepository, true)));
        Assert.IsNull(await reopenedRepository.TryLoadObject(SlotId, RsaPrivateKeyId, default));
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task StoreObject_Reopen_ObjectFound(bool migrated)
    {
        using OldDatabase database = OldDatabase.Extract(FixtureFile);
        DataObject dataObject = new DataObject()
        {
            CkaLabel = "New data",
            CkaToken = true,
            CkaPrivate = false,
            CkaApplication = "Compatibility test",
            CkaValue = new byte[] { 1, 2, 3 }
        };

        using (ServiceProvider provider = await Open(database, migrated))
        {
            await provider.GetRequiredService<IPersistentRepository>().StoreObject(SlotId, dataObject, default);
        }

        using ServiceProvider reopened = database.Open();
        IPersistentRepository reopenedRepository = reopened.GetRequiredService<IPersistentRepository>();

        StorageObject found = (await Find(reopenedRepository, CKA.CKA_LABEL, AttributeValue.Create("New data"))).Single();
        Assert.AreEqual(dataObject.Id, found.Id);
        CollectionAssert.AreEqual(new byte[] { 1, 2, 3 }, ((DataObject)found).CkaValue);
        Assert.HasCount(AllObjects.Length + 1, await FindAll(reopenedRepository, true));
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task SetPin_Reopen_NewPinValid(bool migrated)
    {
        using OldDatabase database = OldDatabase.Extract(FixtureFile);
        using (ServiceProvider provider = await Open(database, migrated))
        {
            IPersistentRepository repository = provider.GetRequiredService<IPersistentRepository>();
            await repository.SetPin(await GetSlot(repository), CKU.CKU_USER, "654321", null, default);
        }

        using ServiceProvider reopened = database.Open();
        IPersistentRepository reopenedRepository = reopened.GetRequiredService<IPersistentRepository>();
        SlotEntity slot = await GetSlot(reopenedRepository);

        Assert.IsTrue(await reopenedRepository.ValidatePin(slot, CKU.CKU_USER, "654321", null, default));
        Assert.IsFalse(await reopenedRepository.ValidatePin(slot, CKU.CKU_USER, UserPin, null, default));
        Assert.IsTrue(await reopenedRepository.ValidatePin(slot, CKU.CKU_SO, SoPin, null, default));
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task CreateSlot_Reopen_NextSlotId(bool migrated)
    {
        using OldDatabase database = OldDatabase.Extract(FixtureFile);
        SlotIds slotIds;
        using (ServiceProvider provider = await Open(database, migrated))
        {
            SlotEntity newSlot = new SlotEntity()
            {
                Description = "New slot",
                IsPlugged = true,
                Token = new TokenInfo()
                {
                    Label = "NewToken",
                    SerialNumber = "0102030405060708"
                }
            };

            slotIds = await provider.GetRequiredService<IPersistentRepository>().CreateSlot(newSlot, new TokenPins("1111", "22222222", null), default);
        }

        using ServiceProvider reopened = database.Open();
        IPersistentRepository reopenedRepository = reopened.GetRequiredService<IPersistentRepository>();
        SlotEntity? slot = await reopenedRepository.GetSlot(slotIds.SlotId, default);

        Assert.AreEqual(SlotId + 1, slotIds.SlotId);
        Assert.IsNotNull(slot);
        Assert.AreEqual("NewToken", slot.Token.Label);
        Assert.IsTrue(await reopenedRepository.ValidatePin(slot, CKU.CKU_USER, "1111", null, default));
        Assert.HasCount(2, await reopenedRepository.GetSlots(new GetSlotSpecification(false), default));
    }

    private static async Task<ServiceProvider> Open(OldDatabase database, bool migrated)
    {
        ServiceProvider provider = database.Open();
        if (migrated)
        {
            DomainResult<MigrationResult> result = await provider.GetRequiredService<IMigrationFacade>().Migrate(new MigrationRequest(), default);
            _ = result.AssertOkValue();
        }

        return provider;
    }

    private static async Task<SlotEntity> GetSlot(IPersistentRepository repository)
    {
        SlotEntity? slot = await repository.GetSlot(SlotId, default);
        Assert.IsNotNull(slot);

        return slot;
    }

    private static ValueTask<IReadOnlyList<StorageObject>> FindAll(IPersistentRepository repository, bool isUserLogged)
    {
        return repository.FindObjects(SlotId, new FindObjectSpecification(new Dictionary<CKA, IAttributeValue>(), isUserLogged), default);
    }

    private static ValueTask<IReadOnlyList<StorageObject>> Find(IPersistentRepository repository, CKA attribute, IAttributeValue value)
    {
        Dictionary<CKA, IAttributeValue> template = new Dictionary<CKA, IAttributeValue>()
        {
            { attribute, value }
        };

        return repository.FindObjects(SlotId, new FindObjectSpecification(template, true), default);
    }

    private static string[] Describe(IEnumerable<StorageObject> storageObjects)
    {
        return storageObjects.Select(Describe).Order(StringComparer.Ordinal).ToArray();
    }

    private static string Describe(StorageObject storageObject)
    {
        string keyType = storageObject.ToMemento().Values.TryGetValue(CKA.CKA_KEY_TYPE, out IAttributeValue? value)
            ? ((CKK)value.AsUint()).ToString()
            : "-";

        return $"{storageObject.Id} {storageObject.CkaClass} {storageObject.CkaLabel} {GetIdHex(storageObject)} {keyType} {(storageObject.CkaPrivate ? "private" : "public")}";
    }

    private static string GetIdHex(StorageObject storageObject)
    {
        return storageObject.ToMemento().Values.TryGetValue(CKA.CKA_ID, out IAttributeValue? value)
            ? Convert.ToHexString(value.AsByteArray())
            : "-";
    }
}
