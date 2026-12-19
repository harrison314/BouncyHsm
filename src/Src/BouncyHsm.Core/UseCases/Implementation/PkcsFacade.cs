using BouncyHsm.Core.Services.Bc;
using BouncyHsm.Core.Services.Contracts;
using BouncyHsm.Core.Services.Contracts.Entities;
using BouncyHsm.Core.Services.Contracts.P11;
using BouncyHsm.Core.Services.Utils;
using BouncyHsm.Core.UseCases.Contracts;
using BouncyHsm.Core.UseCases.Implementation.Generators;
using BouncyHsm.Core.UseCases.Implementation.Visitors;
using Microsoft.Extensions.Logging;
using Org.BouncyCastle.Asn1;
using Org.BouncyCastle.Asn1.Nist;
using Org.BouncyCastle.Asn1.Ocsp;
using Org.BouncyCastle.Asn1.Pkcs;
using Org.BouncyCastle.Asn1.X509;
using Org.BouncyCastle.Asn1.X9;
using Org.BouncyCastle.Crypto.Operators;
using Org.BouncyCastle.Pkcs;
using Org.BouncyCastle.X509;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;

namespace BouncyHsm.Core.UseCases.Implementation;

public class PkcsFacade : IPkcsFacade
{
    private readonly IPersistentRepository persistentRepository;
    private readonly TimeProvider timeProvider;
    private readonly ILogger<PkcsFacade> logger;

    public PkcsFacade(IPersistentRepository persistentRepository, TimeProvider timeProvider, ILogger<PkcsFacade> logger)
    {
        this.persistentRepository = persistentRepository;
        this.timeProvider = timeProvider;
        this.logger = logger;
    }

    public async ValueTask<DomainResult<Guid>> ImportP12(ImportP12Request request, CancellationToken cancellationToken)
    {
        this.logger.LogTrace("Entering to ImportP12");

        Services.Contracts.Entities.SlotEntity? slot = await this.persistentRepository.GetSlot(request.SlotId, cancellationToken);
        if (slot == null)
        {
            this.logger.LogError("SlotId {slotId} not found.", request.SlotId);
            return new DomainResult<Guid>.InvalidInput("SlotId not found.");
        }

        if (request.ImportMode == PrivateKeyImportMode.LocalInQualifiedArea && !slot.Token.SimulateQualifiedArea)
        {
            this.logger.LogError("SlotId {slotId} not contains token with qualified area.", request.SlotId);
            return new DomainResult<Guid>.InvalidInput("SlotId  not contains token with qualified area.");
        }

        try
        {
            P12ObjectsGenerator p12ObjectsGenerator = new P12ObjectsGenerator(request.Pkcs12Content,
                request.Password,
                request.CkaLabel,
                request.CkaId);
            p12ObjectsGenerator.ImportMode = request.ImportMode;

            List<StorageObject> objects = new List<StorageObject>
        {
            p12ObjectsGenerator.CreatePrivateKey(),
            p12ObjectsGenerator.CreatePublicKey(),
            p12ObjectsGenerator.CreateCertificate()
        };

            if (request.ImportChain)
            {
                objects.AddRange(p12ObjectsGenerator.GetCertificateChain());
            }

            foreach (StorageObject storageObject in objects)
            {
                storageObject.Validate();
            }


            foreach (StorageObject storageObject in objects)
            {
                await this.persistentRepository.StoreObject(request.SlotId,
                    storageObject,
                    cancellationToken);
            }

            this.logger.LogInformation("Successful imported Pkcs12 file into private key {privateKeyId}, publicKey {publicKeyId} and certificate {certificateId}.",
                objects[0].Id,
                objects[1].Id,
                objects[2].Id);

            return new DomainResult<Guid>.Ok(objects[0].Id);
        }
        catch (System.IO.IOException ex) when (ex.Message.Contains("MAC invalid"))
        {
            this.logger.LogError(ex, "Probably invalid password for P12.");
            return new DomainResult<Guid>.InvalidInput("Invalid password.");
        }
        catch (BouncyHsmInvalidInputException ex)
        {
            this.logger.LogError(ex, "Invalid input.");
            return new DomainResult<Guid>.InvalidInput(ex.Message);
        }
        catch (Exception ex)
        {
            this.logger.LogError(ex, "Unexecuted exception during import p12 file.");
            throw;
        }
    }

    public async ValueTask<DomainResult<PkcsObjects>> GetObjects(uint slotId, CancellationToken cancellationToken)
    {
        this.logger.LogTrace("Entering to GetObjects with slotId {slotId}.", slotId);

        if (await this.persistentRepository.GetSlot(slotId, cancellationToken) == null)
        {
            this.logger.LogError("Slot with slotId {slotId} not found.", slotId);
            return new DomainResult<PkcsObjects>.NotFound();
        }

        IEnumerable<PrivateKeyObject> privateKeys = await this.FindObjects<PrivateKeyObject>(slotId, CKO.CKO_PRIVATE_KEY, cancellationToken);
        IEnumerable<PublicKeyObject> publicKeys = await this.FindObjects<PublicKeyObject>(slotId, CKO.CKO_PUBLIC_KEY, cancellationToken);
        IEnumerable<X509CertificateObject> certificates = await this.FindObjects<X509CertificateObject>(slotId,
            CKO.CKO_CERTIFICATE,
            cancellationToken,
            new KeyValuePair<CKA, IAttributeValue>(CKA.CKA_CERTIFICATE_TYPE, AttributeValue.Create((uint)CKC.CKC_X_509)));

        StorageObjectDescriptionVisitor descriptionVisitor = new StorageObjectDescriptionVisitor();

        List<PkcsObjectInfo> objects = privateKeys.Select(t => new
        {
            key = new LabelIdPair(t.CkaLabel, t.CkaId, false),
            type = CKO.CKO_PRIVATE_KEY,
            id = t.Id,
            alwaysAuthenticate = t.CkaAlwaysAuthenticate,
            canSign = t is not MontgomeryPrivateKeyObject && t is not MlKemPrivateKeyObject && t is not HssPrivateKeyObject, //Fix current state
            canCreateCsr = t is not MontgomeryPrivateKeyObject && t is not HssPrivateKeyObject,
            description = t.Accept(descriptionVisitor),
            subject = null as string
        })
            .Concat(publicKeys.Select(t => new
            {
                key = new LabelIdPair(t.CkaLabel, t.CkaId, false),
                type = CKO.CKO_PUBLIC_KEY,
                id = t.Id,
                alwaysAuthenticate = false,
                canSign = false,
                canCreateCsr = false,
                description = t.Accept(descriptionVisitor),
                subject = null as string
            }))
            .Concat(certificates.Select(t => new
            {
                key = new LabelIdPair(t.CkaLabel, t.CkaId, t.CkaCertificateCategory == CKCertificateCategory.CK_CERTIFICATE_CATEGORY_AUTHORITY),
                type = CKO.CKO_CERTIFICATE,
                id = t.Id,
                alwaysAuthenticate = false,
                canSign = false,
                canCreateCsr = false,
                description = t.Accept(descriptionVisitor),
                subject = this.TryParseCertSubject(t)
            }))
            .GroupBy(t => t.key)
            .Select(t => new PkcsObjectInfo()
            {
                CkaLabel = t.Key.CkaLabel,
                CkaId = t.Key.CkaId,
                Objects = t.Select(q => new PkcsSpecificObject(q.type, q.id, q.description)).OrderByDescending(o => (uint)o.CkaClass).ToArray(),
                AlwaysAuthenticate = t.Any(q => q.alwaysAuthenticate),
                CanSign = t.Any(q => q.canSign),
                CanCreateCsr = t.Any(q => q.canSign) || t.Any(q => q.canCreateCsr),
                Subject = t.Select(q => q.subject).FirstOrDefault(q => q != null)
            })
            .ToList();

        this.logger.LogTrace("Found {count} PKCS objects.", objects.Count);

        return new DomainResult<PkcsObjects>.Ok(new PkcsObjects(objects));
    }

    public async ValueTask<DomainResult<byte[]>> GeneratePkcs10(GeneratePkcs10Request request, CancellationToken cancellationToken)
    {
        this.logger.LogTrace("Entering to GetObjects with slotId {slotId}, PrivateKeyId {PrivateKeyId}, PublicKeyId {PublicKeyId}.",
            request.SlotId,
            request.PrivateKeyId,
            request.PublicKeyId);

        StorageObject? privSo = await this.persistentRepository.TryLoadObject(request.SlotId, request.PrivateKeyId, cancellationToken);
        if (privSo == null)
        {
            this.logger.LogError("Private key not found. SlotId {slotId}, object id {objectId}.", request.SlotId, request.PrivateKeyId);
            return new DomainResult<byte[]>.NotFound();
        }

        PrivateKeyObject? privKo = privSo as PrivateKeyObject;
        if (privKo == null)
        {
            this.logger.LogError("Object in slotId {slotId}, object id {objectId} is not private key.", request.SlotId, request.PrivateKeyId);
            return new DomainResult<byte[]>.InvalidInput("PrivateKeyId is not private key.");
        }

        if (privKo is HssPrivateKeyObject)
        {
            this.logger.LogError("HSS key in slotId {slotId}, object id {objectId} can not be used for certificate or CSR signing.", request.SlotId, request.PrivateKeyId);
            return new DomainResult<byte[]>.InvalidInput("HSS keys can not be used for certificate or CSR signing.");
        }

        StorageObject? pubSo = await this.persistentRepository.TryLoadObject(request.SlotId, request.PublicKeyId, cancellationToken);
        if (pubSo == null)
        {
            this.logger.LogError("Public key not found. SlotId {slotId}, object id {objectId}.", request.SlotId, request.PublicKeyId);
            return new DomainResult<byte[]>.NotFound();
        }

        PublicKeyObject? pubKo = pubSo as PublicKeyObject;
        if (pubKo == null)
        {
            this.logger.LogError("Object in slotId {slotId}, object id {objectId} is not public key.", request.SlotId, request.PublicKeyId);
            return new DomainResult<byte[]>.InvalidInput("PublicKeyId is not public key.");
        }

        X509Name subject = request.Subject.Match(text => new X509Name(dirName: text.X509NameText),
            oidValuePairs => new X509Name(oidValuePairs.Pairs.Select(t => new Org.BouncyCastle.Asn1.DerObjectIdentifier(t.Oid)).ToList(),
                 oidValuePairs.Pairs.Select(t => t.Value).ToList()));

        if (pubKo is MlKemPublicKeyObject mlKemPublicKeyObject)
        {
            Pkcs10CertificationRequest mlKemCertificationRequest = MlKemCsrGenerator.GenerateRequest(this.timeProvider,
                subject,
                TimeSpan.FromDays(365),
                (Org.BouncyCastle.Crypto.Parameters.MLKemPublicKeyParameters)mlKemPublicKeyObject.GetPublicKey(),
                new Org.BouncyCastle.Security.SecureRandom());

            this.logger.LogWarning("Create CSR for ML-KEM key by RFC 9883 with self-signed certificate - it is experimental feature.");
            return new DomainResult<byte[]>.Ok(mlKemCertificationRequest.GetEncoded());
        }

        string algorithm = this.GetSignatureName(privKo, request.SignatureDigestHint);

        Pkcs10CertificationRequest certificationRequest = new Pkcs10CertificationRequest(algorithm,
            subject,
            pubKo.GetSubjectPublicKeyInfo(),
            null,
            privKo.GetPrivateKey());

        return new DomainResult<byte[]>.Ok(certificationRequest.GetEncoded());
    }

    public async ValueTask<DomainResult<Guid>> GenerateSelfSignedCert(GenerateSelfSignedCertRequest request, CancellationToken cancellationToken)
    {
        this.logger.LogTrace("Entering to GenerateSelfSignedCert with slotId {slotId}, PrivateKeyId {PrivateKeyId}, PublicKeyId {PublicKeyId}.",
            request.SlotId,
            request.PrivateKeyId,
            request.PublicKeyId);

        if (request.Validity < TimeSpan.Zero)
        {
            this.logger.LogError("Validity is less than zero.");
            return new DomainResult<Guid>.InvalidInput("Validity is less than zero.");
        }

        StorageObject? privSo = await this.persistentRepository.TryLoadObject(request.SlotId, request.PrivateKeyId, cancellationToken);
        if (privSo == null)
        {
            this.logger.LogError("Private key not found. SlotId {slotId}, object id {objectId}.", request.SlotId, request.PrivateKeyId);
            return new DomainResult<Guid>.NotFound();
        }

        PrivateKeyObject? privKo = privSo as PrivateKeyObject;
        if (privKo == null)
        {
            this.logger.LogError("Object in slotId {slotId}, object id {objectId} is not private key.", request.SlotId, request.PrivateKeyId);
            return new DomainResult<Guid>.InvalidInput("PrivateKeyId is not private key.");
        }

        if (privKo is HssPrivateKeyObject)
        {
            this.logger.LogError("HSS key in slotId {slotId}, object id {objectId} can not be used for certificate or CSR signing.", request.SlotId, request.PrivateKeyId);
            return new DomainResult<Guid>.InvalidInput("HSS keys can not be used for certificate or CSR signing.");
        }

        StorageObject? pubSo = await this.persistentRepository.TryLoadObject(request.SlotId, request.PublicKeyId, cancellationToken);
        if (pubSo == null)
        {
            this.logger.LogError("Public key not found. SlotId {slotId}, object id {objectId}.", request.SlotId, request.PublicKeyId);
            return new DomainResult<Guid>.NotFound();
        }

        PublicKeyObject? pubKo = pubSo as PublicKeyObject;
        if (pubKo == null)
        {
            this.logger.LogError("Object in slotId {slotId}, object id {objectId} is not public key.", request.SlotId, request.PublicKeyId);
            return new DomainResult<Guid>.InvalidInput("PublicKeyId is not public key.");
        }

        X509Name subject = request.Subject.Match(text => new X509Name(dirName: text.X509NameText),
            oidValuePairs => new X509Name(oidValuePairs.Pairs.Select(t => new Org.BouncyCastle.Asn1.DerObjectIdentifier(t.Oid)).ToList(),
                 oidValuePairs.Pairs.Select(t => t.Value).ToList()));

        string algorithm = this.GetSignatureName(privKo, request.SignatureDigestHint);

        Asn1SignatureFactory asn1SignatureFactory = new Asn1SignatureFactory(algorithm,
            privKo.GetPrivateKey());

        DateTimeOffset utcNow = this.timeProvider.GetUtcNow();
        X509V3CertificateGenerator generator = new X509V3CertificateGenerator();
        generator.SetIssuerDN(subject);
        generator.SetSubjectDN(subject);
        generator.SetSerialNumber(Org.BouncyCastle.Math.BigInteger.One);
        generator.SetSubjectPublicKeyInfo(pubKo.GetSubjectPublicKeyInfo());
        generator.SetNotBefore(utcNow.UtcDateTime);
        generator.SetNotAfter(utcNow.Add(request.Validity).UtcDateTime);
        generator.AddExtension(X509Extensions.KeyUsage, false, this.CreateKeyUsage(privKo));
        X509Certificate certificate = generator.Generate(asn1SignatureFactory);

        this.logger.LogDebug("Certificate generated.");

        X509CertificateWrapper certificateWrapper = X509CertificateWrapper.FromInstance(certificate);
        X509CertObjectGenerator objectGenerator = new X509CertObjectGenerator(certificateWrapper,
           privKo.CkaId,
           privKo.CkaLabel);

        X509CertificateObject certificateObject = objectGenerator.CreateCertificateObject(false);

        await this.persistentRepository.StoreObject(request.SlotId, certificateObject, cancellationToken);
        this.logger.LogInformation("Generate self-signed certificate and imported into slot {slotId} with object id {objectId}.",
            request.SlotId,
            certificateObject.Id);

        return new DomainResult<Guid>.Ok(certificateObject.Id);
    }

    public async ValueTask<DomainResult<Guid>> ImportX509Certificate(ImportX509CertificateRequest request, CancellationToken cancellationToken)
    {
        this.logger.LogTrace("Entering to ImportX509Certificate with slotId {slotId}, PrivateKeyId {PrivateKeyId}.",
           request.SlotId,
           request.PrivateKeyId);

        StorageObject? privSo = await this.persistentRepository.TryLoadObject(request.SlotId, request.PrivateKeyId, cancellationToken);
        if (privSo == null)
        {
            this.logger.LogError("Private key not found. SlotId {slotId}, object id {objectId}.", request.SlotId, request.PrivateKeyId);
            return new DomainResult<Guid>.NotFound();
        }

        PrivateKeyObject? privKo = privSo as PrivateKeyObject;
        if (privKo == null)
        {
            this.logger.LogError("Object in slotId {slotId}, object id {objectId} is not private key.", request.SlotId, request.PrivateKeyId);
            return new DomainResult<Guid>.InvalidInput("PrivateKeyId is not private key.");
        }

        X509CertificateWrapper certificate;
        try
        {
            certificate = X509CertificateWrapper.FromInstance(request.Certificate);
        }
        catch (Exception ex)
        {
            this.logger.LogError(ex, "Problem during parse X509 certificate.");
            return new DomainResult<Guid>.InvalidInput("Certificate is not valid X509 certificate.");
        }

        if (certificate.KeyType != privKo.CkaKeyType)
        {
            this.logger.LogError("Imported certificate is not match from private key. Certificate has key type {CertificateKeyType} private key type is {PrivateKeyType}.",
                certificate.KeyType,
                privKo.CkaKeyType);
            return new DomainResult<Guid>.InvalidInput("Imported certificate is not match from private key.");
        }

        if (!certificate.CheckPrivateKey(privKo.GetPrivateKey()))
        {
            this.logger.LogError("Imported certificate is not match from private key. Keys not match.");
            return new DomainResult<Guid>.InvalidInput("Imported certificate is not match from private key.");
        }

        X509CertObjectGenerator generator = new X509CertObjectGenerator(certificate,
            privKo.CkaId,
            privKo.CkaLabel);

        X509CertificateObject certificateObject = generator.CreateCertificateObject(false);

        await this.persistentRepository.StoreObject(request.SlotId, certificateObject, cancellationToken);
        this.logger.LogInformation("Certificate imported into slot {slotId} with object id {objectId}.",
            request.SlotId,
            certificateObject.Id);

        return new DomainResult<Guid>.Ok(certificateObject.Id);
    }

    public async ValueTask<VoidDomainResult> DeleteAssociatedObjects(uint slotId, Guid objectId, CancellationToken cancellationToken)
    {
        this.logger.LogTrace("Entering to DeleteAssociatedObjects with objectId {objectId}.", objectId);

        StorageObject? storageObject = await this.persistentRepository.TryLoadObject(slotId, objectId, cancellationToken);
        if (storageObject == null)
        {
            this.logger.LogError("Object with id {objectId} not found.", objectId);
            return new VoidDomainResult.NotFound();
        }

        AttributeValueResult idResult = storageObject.GetValue(CKA.CKA_ID, CryptoApiObjectGetValueMode.Default);
        IAttributeValue? ckaId = await idResult.GetOkOrComputed();
        if (ckaId == null)
        {
            return new VoidDomainResult.InvalidInput("Object is not PKCS object (does not contains CKA_ID).");
        }

        System.Diagnostics.Debug.Assert(ckaId != null);

        Dictionary<CKA, IAttributeValue> searchTemplate = new Dictionary<CKA, IAttributeValue>()
        {
            {CKA.CKA_LABEL, AttributeValue.Create(storageObject.CkaLabel) },
            {CKA.CKA_ID, ckaId }
        };

        FindObjectSpecification specification = new FindObjectSpecification(searchTemplate, true);
        IReadOnlyList<StorageObject> foundObjects = await this.persistentRepository.FindObjects(slotId, specification, cancellationToken);

        foreach (StorageObject foundObject in foundObjects)
        {
            StorageObject? currentObject = foundObject;

            using IDisposable? writeLock = await ObjectWriteLocks.Acquire(foundObject, cancellationToken);
            if (writeLock != null)
            {
                // Stateful key: re-load inside the lock; it could have been destroyed meanwhile.
                currentObject = await this.persistentRepository.TryLoadObject(slotId, foundObject.Id, cancellationToken);
                if (currentObject == null)
                {
                    this.logger.LogDebug("Object with id {objectId} no longer exists, skipping delete.", foundObject.Id);
                    continue;
                }
            }

            await this.persistentRepository.DestroyObject(slotId, currentObject, cancellationToken);
            this.logger.LogInformation("Delete object with id {objectId}.", foundObject.Id);
        }

        return new VoidDomainResult.Ok();
    }

    public async ValueTask<DomainResult<CertificateDetail>> ParseCertificate(uint slotId, Guid objectId, CancellationToken cancellationToken)
    {
        this.logger.LogTrace("Entering to ParseCertificate with slotId {slotId}, objectId {objectId}.", slotId, objectId);

        StorageObject? storageObject = await this.persistentRepository.TryLoadObject(slotId, objectId, cancellationToken);
        if (storageObject == null)
        {
            this.logger.LogError("Certificate not found. SlotId {slotId}, object id {objectId}.", slotId, objectId);
            return new DomainResult<CertificateDetail>.NotFound();
        }

        X509CertificateObject? certificateObject = storageObject as X509CertificateObject;
        if (certificateObject == null)
        {
            this.logger.LogError("Object in slotId {slotId}, object id {objectId} is not X509Certificate.", slotId, objectId);
            return new DomainResult<CertificateDetail>.InvalidInput("PrivateKeyId is not X509Certificate.");
        }

        X509CertificateParser parser = new X509CertificateParser();
        X509Certificate certificate = parser.ReadCertificate(certificateObject.CkaValue);

        CertificateDetail result = new CertificateDetail()
        {
            Subject = certificate.SubjectDN.ToString(),
            Issuer = certificate.IssuerDN.ToString(),
            NotAfter = certificate.NotAfter.ToUniversalTime(),
            NotBefore = certificate.NotBefore.ToUniversalTime(),
            SerialNumber = certificate.SerialNumber.ToString(16),
            Thumbprint = certificate.GetThumbprint(),
            SignatureAlgorithm = certificate.SigAlgName
        };

        return new DomainResult<CertificateDetail>.Ok(result);
    }

    public async ValueTask<DomainResult<IReadOnlyList<Guid>>> ImportPem(ImportPemRequest request, CancellationToken cancellationToken)
    {
        this.logger.LogTrace("Entering to ImportPem");

        Services.Contracts.Entities.SlotEntity? slot = await this.persistentRepository.GetSlot(request.SlotId, cancellationToken);
        if (slot == null)
        {
            this.logger.LogError("SlotId {slotId} not found.", request.SlotId);
            return new DomainResult<IReadOnlyList<Guid>>.InvalidInput("SlotId not found.");
        }

        if (request.Hints.ImportMode == PrivateKeyImportMode.LocalInQualifiedArea && !slot.Token.SimulateQualifiedArea)
        {
            this.logger.LogError("SlotId {slotId} not contains token with qualified area.", request.SlotId);
            return new DomainResult<IReadOnlyList<Guid>>.InvalidInput("SlotId  not contains token with qualified area.");
        }

        PemObjectGenerator pemObjectGenerator = new PemObjectGenerator(request.CkaId ?? RandomNumberGenerator.GetBytes(32),
            request.CkaLabel);
        pemObjectGenerator.ForWrap = request.Hints.ForWrap;
        pemObjectGenerator.ForEncryption = request.Hints.ForEncryption;
        pemObjectGenerator.ForEncapsulation = request.Hints.ForEncapsulation;
        pemObjectGenerator.ForDerivation = request.Hints.ForDerivation;
        pemObjectGenerator.ForSigning = request.Hints.ForSigning;
        pemObjectGenerator.ImportMode = request.Hints.ImportMode;

        IReadOnlyList<StorageObject> storageObjects;
        try
        {
            storageObjects = pemObjectGenerator.GenerateObjects(request.Pem, request.Password?.ToCharArray());
        }
        catch (IOException ex)
        {
            this.logger.LogError(ex, "PEM is invalid. {Description}", ex.Message);
            return new DomainResult<IReadOnlyList<Guid>>.InvalidInput($"PEM is invalid. {ex.Message}");
        }
        catch (Exception ex)
        {
            this.logger.LogError(ex, "PEM is invalid.");
            return new DomainResult<IReadOnlyList<Guid>>.InvalidInput($"PEM is invalid.");
        }

        foreach (StorageObject storageObject in storageObjects)
        {
            storageObject.Validate();
        }

        foreach (StorageObject storageObject in storageObjects)
        {
            await this.persistentRepository.StoreObject(request.SlotId, storageObject, cancellationToken);
            this.logger.LogInformation("Object from PEM {object} imported into slot {slotId} with object id {objectId}.",
                storageObject,
                request.SlotId,
                storageObject.Id);
        }

        return new DomainResult<IReadOnlyList<Guid>>.Ok(storageObjects.Select(t => t.Id).ToList());
    }

    private KeyUsage CreateKeyUsage(PrivateKeyObject keyObject)
    {
        int value = 0;
        if (keyObject.CkaDecrypt)
        {
            value |= KeyUsage.DataEncipherment;
        }

        if (keyObject.CkaUnwrap)
        {
            value |= KeyUsage.KeyEncipherment;
        }

        if (keyObject.CkaDerive)
        {
            value |= KeyUsage.KeyAgreement;
        }

        if (keyObject.CkaSign)
        {
            value |= KeyUsage.DigitalSignature | KeyUsage.NonRepudiation | KeyUsage.KeyCertSign | KeyUsage.CrlSign;
        }

        return new KeyUsage(value);
    }

    private string? TryParseCertSubject(X509CertificateObject? x509CertificateObject)
    {
        if (x509CertificateObject == null || x509CertificateObject.CkaValue.Length == 0)
        {
            return null;
        }

        X509CertificateParser parser = new X509CertificateParser();
        X509Certificate cert = parser.ReadCertificate(x509CertificateObject.CkaValue);

        return cert.SubjectDN.ToString();
    }

    private async ValueTask<IEnumerable<T>> FindObjects<T>(uint slotId, CKO cko, CancellationToken cancellationToken, params IEnumerable<KeyValuePair<CKA, IAttributeValue>> additionalConstraints)
        where T : StorageObject
    {
        this.logger.LogTrace("Entering to FindObjects with slotId {slotId}m cko {cko}.", slotId, cko);

        Dictionary<CKA, IAttributeValue> searchTemplate = new Dictionary<CKA, IAttributeValue>()
        {
            {CKA.CKA_CLASS, AttributeValue.Create((uint) cko) }
        };

        foreach ((CKA attrType, IAttributeValue attrValue) in additionalConstraints)
        {
            searchTemplate.Add(attrType, attrValue);
        }

        FindObjectSpecification specification = new FindObjectSpecification(searchTemplate, true);
        IReadOnlyList<StorageObject> result = await this.persistentRepository.FindObjects(slotId, specification, cancellationToken);
        return result.OfType<T>();
    }

    private string GetEdwardsSignatureOid(PrivateKeyObject privateKeyObject)
    {
        System.Diagnostics.Debug.Assert(privateKeyObject.CkaKeyType == CKK.CKK_EC_EDWARDS, "Key type is not Edwards.");

        IAttributeValue value = privateKeyObject.GetValue(CKA.CKA_EC_PARAMS, CryptoApiObjectGetValueMode.Default).UnwrapOk().Value;

        // Works because OID for key is same as oid for signature
        DerObjectIdentifier curveOid = EdEcUtils.GetOidFromParams(value.AsByteArray());
        return curveOid.Id;
    }

    private string GetMlDsaSignatureName(PrivateKeyObject privateKeyObject)
    {
        System.Diagnostics.Debug.Assert(privateKeyObject.CkaKeyType == CKK.CKK_ML_DSA, "Key type is not ML-DSA.");

        return MlDsaUtils.GetSignatureAlgorithmName(((MlDsaPrivateKeyObject)privateKeyObject).CkaParameterSet);
    }

    private string GetSlhDsaSignatureName(PrivateKeyObject privateKeyObject)
    {
        System.Diagnostics.Debug.Assert(privateKeyObject.CkaKeyType == CKK.CKK_SLH_DSA, "Key type is not SLH-DSA.");

        return SlhDsaUtils.GetSignatureAlgorithmName(((SlhDsaPrivateKeyObject)privateKeyObject).CkaParameterSet);
    }

    private string GetSignatureName(PrivateKeyObject privateKeyObject, PkcsDigestAlgorithm digestAlgorithm)
    {
        this.logger.LogTrace("Entering to GetSignatureName with keyType {KeyType}, digest hint {DigestHint}.",
            privateKeyObject.CkaKeyType,
            digestAlgorithm);

        return (privateKeyObject.CkaKeyType, digestAlgorithm) switch
        {
            (CKK.CKK_RSA, PkcsDigestAlgorithm.SHA256) => PkcsObjectIdentifiers.Sha256WithRsaEncryption.Id,
            (CKK.CKK_RSA, PkcsDigestAlgorithm.SHA384) => PkcsObjectIdentifiers.Sha384WithRsaEncryption.Id,
            (CKK.CKK_RSA, PkcsDigestAlgorithm.SHA512) => PkcsObjectIdentifiers.Sha512WithRsaEncryption.Id,
            (CKK.CKK_RSA, PkcsDigestAlgorithm.SHA3_256) => NistObjectIdentifiers.IdRsassaPkcs1V15WithSha3_256.Id,
            (CKK.CKK_RSA, PkcsDigestAlgorithm.SHA3_384) => NistObjectIdentifiers.IdRsassaPkcs1V15WithSha3_384.Id,
            (CKK.CKK_RSA, PkcsDigestAlgorithm.SHA3_512) => NistObjectIdentifiers.IdRsassaPkcs1V15WithSha3_512.Id,

            (CKK.CKK_ECDSA, PkcsDigestAlgorithm.SHA256) => X9ObjectIdentifiers.ECDsaWithSha256.Id,
            (CKK.CKK_ECDSA, PkcsDigestAlgorithm.SHA384) => X9ObjectIdentifiers.ECDsaWithSha384.Id,
            (CKK.CKK_ECDSA, PkcsDigestAlgorithm.SHA512) => X9ObjectIdentifiers.ECDsaWithSha512.Id,
            (CKK.CKK_ECDSA, PkcsDigestAlgorithm.SHA3_256) => NistObjectIdentifiers.IdEcdsaWithSha3_256.Id,
            (CKK.CKK_ECDSA, PkcsDigestAlgorithm.SHA3_384) => NistObjectIdentifiers.IdEcdsaWithSha3_384.Id,
            (CKK.CKK_ECDSA, PkcsDigestAlgorithm.SHA3_512) => NistObjectIdentifiers.IdEcdsaWithSha3_512.Id,

            (CKK.CKK_EC_EDWARDS, _) => this.GetEdwardsSignatureOid(privateKeyObject),
            (CKK.CKK_ML_DSA, _) => this.GetMlDsaSignatureName(privateKeyObject),
            (CKK.CKK_SLH_DSA, _) => this.GetSlhDsaSignatureName(privateKeyObject),
            _ => throw new InvalidProgramException($"Enum value {privateKeyObject.CkaKeyType} is not supported.")
        };
    }
}
