using BouncyHsm.Core.Rpc;
using BouncyHsm.Core.Services.Contracts.Entities;
using BouncyHsm.Core.Services.Contracts;
using BouncyHsm.Core.Services.P11Handlers.Common;
using Microsoft.Extensions.Logging;
using BouncyHsm.Core.Services.Contracts.P11;
using BouncyHsm.Core.Services.Utils;

namespace BouncyHsm.Core.Services.P11Handlers;

public partial class SetAttributeValueHandler : IRpcRequestHandler<SetAttributeValueRequest, SetAttributeValueEnvelope>
{
    private readonly IP11HwServices hwServices;
    private readonly ILogger<SetAttributeValueHandler> logger;

    public SetAttributeValueHandler(IP11HwServices hwServices, ILogger<SetAttributeValueHandler> logger)
    {
        this.hwServices = hwServices;
        this.logger = logger;
    }

    public async Task<SetAttributeValueEnvelope> Handle(SetAttributeValueRequest request, CancellationToken cancellationToken)
    {
        this.logger.LogTrace("Entering to Handle with sessionId {SessionId} objectHandle {ObjectHandle}.",
            request.SessionId,
            request.ObjectHandle);

        IMemorySession memorySession = this.hwServices.ClientAppCtx.EnsureMemorySession(request.AppId);
        await memorySession.CheckIsSlotPlugged(request.SessionId, this.hwServices, cancellationToken);
        IP11Session p11Session = memorySession.EnsureSession(request.SessionId);

        StorageObject storageObject = await this.hwServices.FindObjectByHandle<StorageObject>(memorySession, p11Session, request.ObjectHandle, cancellationToken);

        using IDisposable? writeLock = await ObjectWriteLocks.Acquire(storageObject, cancellationToken);
        if (writeLock != null)
        {
            // Stateful key: re-load inside the lock so we never persist a stale key state.
            storageObject = await this.hwServices.FindObjectByHandle<StorageObject>(memorySession, p11Session, request.ObjectHandle, cancellationToken);
        }

        if (!storageObject.CkaModifiable)
        {
            throw new RpcPkcs11Exception(CKR.CKR_ACTION_PROHIBITED, $"Object with id {storageObject.Id} can set CKA_MODIFIABLE to false.");
        }

        bool storeOnToken = storageObject.CkaToken;

        Dictionary<CKA, IAttributeValue> dictionaryTemplate = AttrTypeUtils.BuildDictionaryTemplate(request.Template);

        try
        {
            foreach ((CKA attributeType, IAttributeValue value) in dictionaryTemplate)
            {
                this.logger.LogDebug("Updating object {objectId} with type {attributeType} value {attributeValue}.", storageObject.Id, attributeType, value);

                if (attributeType is CKA.CKA_TOKEN
                    or CKA.CKA_PRIVATE
                    or CKA.CKA_DESTROYABLE)
                {
                    throw new RpcPkcs11Exception(CKR.CKR_TEMPLATE_INCONSISTENT, $"SetAttributeValue is inconsistent with object with id {storageObject.Id}. Attribute {attributeType} can by updated.");
                }

                storageObject.SetValue(attributeType, value, true);
            }
        }
        catch (RpcPkcs11Exception ex) when (ex.ReturnValue == CKR.CKR_ATTRIBUTE_TYPE_INVALID)
        {
            throw new RpcPkcs11Exception(CKR.CKR_TEMPLATE_INCONSISTENT, $"SetAttributeValue is inconsistent with object with id {storageObject.Id}.", ex);
        }

        if (storeOnToken != storageObject.CkaToken)
        {
            throw new RpcPkcs11Exception(CKR.CKR_GENERAL_ERROR, "Attribute CKA_TOKEN is not modifiable in BouncyHsm.");
        }

        storageObject.ReComputeAttributes();
        storageObject.Validate();

        if (storageObject.CkaToken)
        {
            if (!p11Session.IsRwSession)
            {
                throw new RpcPkcs11Exception(CKR.CKR_SESSION_READ_ONLY, "A read-write session is required to write to the token.");
            }

            await this.hwServices.Persistence.UpdateObject(p11Session.SlotId, storageObject, cancellationToken);
            this.logger.LogInformation("Update object with id {objectId} on token.", storageObject.Id);
        }
        else
        {
            memorySession.UpdateObject(p11Session, storageObject);
            this.logger.LogInformation("Update object with id {objectId} in session {sessionId}.", storageObject.Id, p11Session.SessionId);
        }

        return new SetAttributeValueEnvelope()
        {
            Rv = (uint)CKR.CKR_OK
        };
    }
}
