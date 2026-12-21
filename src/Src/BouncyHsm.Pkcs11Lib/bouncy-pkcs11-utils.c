#include <stdlib.h>
#include <string.h>
#include <ctype.h>
#include <assert.h>

#include "bouncy-pkcs11.h"
#include "rpc/rpc.h"
#include "logger.h"
#include "platformHelper.h"
#include "globalContext.h"

#include "bouncy-pkcs11-utils.h"

void SetPaddedStrSafe(CK_UTF8CHAR* destination, size_t destinationSize, const char* src)
{
    LOG_TRACE_ENTERING_TO_FUNCTION();

    if (destination == NULL || src == NULL)
    {
        log_message(LOG_LEVEL_ERROR, "Bad argument destination or src is NULL in function %s.", __FUNCTION__);
        return;
    }

    size_t copySize = strlen(src);
    if (copySize > destinationSize)
    {
        copySize = destinationSize;
    }

    memset((void*)destination, ' ', destinationSize);
    memcpy((void*)destination, src, copySize);
}

void CopyPaddedStrToStr(char* destination, size_t destinationSize, const CK_UTF8CHAR* src)
{
    LOG_TRACE_ENTERING_TO_FUNCTION();

    if (destination == NULL)
    {
        log_message(LOG_LEVEL_ERROR, "Bad argument destination is NULL in function %s.", __FUNCTION__);
        return;
    }

    if (destinationSize == 0)
    {
        return;
    }

    if (src == NULL)
    {
        destination[0] = '\0';
        return;
    }

    size_t i = 0;
    while (i < destinationSize - 1 && src[i] != '\0')
    {
        destination[i] = (char)src[i];
        i++;
    }

    destination[i] = '\0';
}

CK_ULONG ConvertCkSpecialUint(CkSpecialUint value)
{
    LOG_TRACE_ENTERING_TO_FUNCTION();

    if (value.UnavailableInformation)
    {
        return CK_UNAVAILABLE_INFORMATION;
    }

    if (value.EffectivelyInfinite)
    {
        return CK_EFFECTIVELY_INFINITE;
    }

    if (value.InformationSensitive)
    {
        return CK_UNAVAILABLE_INFORMATION;
    }

    return (CK_ULONG)value.Value;
}

static void CopyCkUlongArrayToUint32Array(ArrayOfuint32_t* destination, CK_ULONG_PTR source)
{
    LOG_TRACE_ENTERING_TO_FUNCTION();

    size_t i;
    size_t length = (size_t)destination->length;
    for (i = 0; i < length; i++)
    {
        destination->array[i] = (uint32_t)source[i];
    }
}

CK_RV ConvertToAttrValueFromNative(CK_ATTRIBUTE_PTR pTemplate, CK_ULONG ulCount, int recursionLevel, AttrValueFromNative** outPtr)
{
    log_message(LOG_LEVEL_INFO, "Entering to function %s with recursionLevel %i", __FUNCTION__, recursionLevel);

    *outPtr = NULL;
    if (recursionLevel > BOUNCY_HSM_LIB_MAX_NESTED_CKARRAYS)
    {
        log_message(LOG_LEVEL_ERROR, "The nested C_ATTRIBUTE[] arrays have reached the maximum allowed nesting depth of %i in the %s function.", BOUNCY_HSM_LIB_MAX_NESTED_CKARRAYS, __FUNCTION__);
        return CKR_MECHANISM_PARAM_INVALID;
    }

    size_t allocCount = (ulCount > 0) ? sizeof(AttrValueFromNative) * ulCount : sizeof(AttrValueFromNative);

    AttrValueFromNative* ptr = (AttrValueFromNative*)malloc(allocCount);
    if (NULL == ptr)
    {
        log_message(LOG_LEVEL_ERROR, "Allocation error malloc returns NULL in ConvertToAttrValueFromNative");
        return CKR_GENERAL_ERROR;
    }

    memset(ptr, 0, allocCount);

    CK_ULONG i;
    for (i = 0; i < ulCount; i++)
    {
        if (pTemplate[i].pValue == NULL && pTemplate[i].ulValueLen != 0)
        {
            log_message(LOG_LEVEL_ERROR, "Template pValue == NULL and ulValueLen != 0 on index %lu in ConvertToAttrValueFromNative.", (unsigned long)i);
            AttrValueFromNative_Destroy(ptr, ulCount);
            return CKR_ATTRIBUTE_VALUE_INVALID;
        }

        ptr[i].ValueBool = false;
        ptr[i].ValueCkUlong = 0;

        ptr[i].AttributeType = (uint32_t)pTemplate[i].type;
        ptr[i].ValueTypeHint = AttrValueFromNative_TypeHint_Binary;
        ptr[i].ValueOverflowHint = 0;
        ptr[i].ValueRawBytes.data = (uint8_t*)pTemplate[i].pValue;
        ptr[i].ValueRawBytes.size = (size_t)pTemplate[i].ulValueLen;
        ptr[i].ValueBool = false;
        ptr[i].ValueCkUlong = 0;
        ptr[i].ValueCkDate = NULL;
        ptr[i].ValueUintArray = NULL;
        ptr[i].ValueTemplate = NULL;

        if (pTemplate[i].type == CKA_ALLOWED_MECHANISMS || pTemplate[i].type == CKA_HSS_LMS_TYPES || pTemplate[i].type == CKA_HSS_LMOTS_TYPES)
        {
            UintArrayData* uintArrayData = (UintArrayData*)malloc(sizeof(UintArrayData));
            if (uintArrayData == NULL)
            {
                log_message(LOG_LEVEL_ERROR, "Allocation error malloc returns NULL in ConvertToAttrValueFromNative");
                AttrValueFromNative_Destroy(ptr, ulCount);

                return CKR_GENERAL_ERROR;
            }

            uintArrayData->Array.length = (int)(pTemplate[i].ulValueLen / sizeof(CK_ULONG));
            uintArrayData->Array.array = (uint32_t*)malloc(uintArrayData->Array.length * sizeof(uint32_t));
            if (uintArrayData->Array.array == NULL)
            {
                log_message(LOG_LEVEL_ERROR, "Allocation error malloc returns NULL in ConvertToAttrValueFromNative");
                free((void*)uintArrayData);
                AttrValueFromNative_Destroy(ptr, ulCount);

                return CKR_GENERAL_ERROR;
            }

            CK_ULONG_PTR ulongArrayValues = (CK_ULONG_PTR)pTemplate[i].pValue;
            CopyCkUlongArrayToUint32Array(&uintArrayData->Array, ulongArrayValues);

            ptr[i].ValueUintArray = uintArrayData;
            ptr[i].ValueRawBytes.size = 0;
            ptr[i].ValueTypeHint |= AttrValueFromNative_TypeHint_UintArray;

            if ((sizeof(CK_ULONG) > sizeof(uint32_t)))
            {
                size_t ulongArrayCount = (pTemplate[i].ulValueLen / sizeof(CK_ULONG));
                size_t uai;
                for (uai = 0; uai < ulongArrayCount; uai++)
                {
                    if (ulongArrayValues[uai] > LIMIT_CSHARP_UINT32_MAX)
                    {
                        ptr[i].ValueOverflowHint |= AttrValueFromNative_TypeHint_UintArray;
                        break;
                    }
                }
            }

            continue;
        }

        if (pTemplate[i].type == CKA_WRAP_TEMPLATE
            || pTemplate[i].type == CKA_UNWRAP_TEMPLATE
            || pTemplate[i].type == CKA_DERIVE_TEMPLATE)
        {
            AttrTemplateValueFromNative* valueTemplate = (AttrTemplateValueFromNative*)malloc(sizeof(AttrTemplateValueFromNative));
            if (valueTemplate == NULL)
            {
                log_message(LOG_LEVEL_ERROR, "Allocation error malloc returns NULL in ConvertToAttrValueFromNative");
                AttrValueFromNative_Destroy(ptr, ulCount);

                return CKR_GENERAL_ERROR;
            }

            CK_ULONG arrayLen = pTemplate[i].ulValueLen / sizeof(CK_ATTRIBUTE);
            valueTemplate->Value.length = (int)arrayLen;
            AttrValueFromNative* nestedAttributes = NULL;
            CK_RV nestedRv = ConvertToAttrValueFromNative((CK_ATTRIBUTE_PTR)pTemplate[i].pValue, arrayLen, recursionLevel + 1, &nestedAttributes);

            if (nestedRv != CKR_OK)
            {
                log_message(LOG_LEVEL_ERROR, "Internal call ConvertToAttrValueFromNative returns NULL");
                AttrValueFromNative_Destroy(ptr, ulCount);
                return nestedRv;
            }
            valueTemplate->Value.array = nestedAttributes;

            ptr[i].ValueTemplate = valueTemplate;
            ptr[i].ValueRawBytes.size = 0;
            ptr[i].ValueTypeHint = AttrValueFromNative_TypeHint_CkAttributeArray;
            continue;
        }

        if (ptr[i].ValueRawBytes.size == sizeof(CK_BBOOL))
        {
            ptr[i].ValueTypeHint |= AttrValueFromNative_TypeHint_Bool;

            CK_BBOOL* boolValue = (CK_BBOOL*)pTemplate[i].pValue;
            ptr[i].ValueBool = *boolValue;
        }

        if (ptr[i].ValueRawBytes.size == sizeof(CK_ULONG))
        {
            ptr[i].ValueTypeHint |= AttrValueFromNative_TypeHint_CkUlong;

            CK_ULONG* ulongValue = (CK_ULONG*)pTemplate[i].pValue;
            ptr[i].ValueCkUlong = (uint32_t)(*ulongValue);

            if ((sizeof(CK_ULONG) > sizeof(uint32_t)) && *ulongValue > LIMIT_CSHARP_UINT32_MAX)
            {
                ptr[i].ValueOverflowHint |= AttrValueFromNative_TypeHint_CkUlong;
            }
        }

        if (ptr[i].ValueRawBytes.size == 0)
        {
            ptr[i].ValueTypeHint |= AttrValueFromNative_TypeHint_CkDate;
        }

        if (ptr[i].ValueRawBytes.size == sizeof(CK_DATE))
        {
            CK_DATE* dateValue = (CK_DATE*)pTemplate[i].pValue;

            if (isdigit(dateValue->day[0])
                && isdigit(dateValue->day[1])
                && isdigit(dateValue->month[0])
                && isdigit(dateValue->month[1])
                && isdigit(dateValue->year[0])
                && isdigit(dateValue->year[1])
                && isdigit(dateValue->year[2])
                && isdigit(dateValue->year[3])
                )
            {
                ptr[i].ValueTypeHint |= AttrValueFromNative_TypeHint_CkDate;
                char* date = (char*)malloc(12);
                if (date == NULL)
                {
                    log_message(LOG_LEVEL_ERROR, "Allocation error malloc returns NULL in ConvertToAttrValueFromNative");
                    AttrValueFromNative_Destroy(ptr, ulCount);

                    return CKR_GENERAL_ERROR;
                }

                date[0] = dateValue->day[0];
                date[1] = dateValue->day[1];
                date[2] = '.';
                date[3] = dateValue->month[0];
                date[4] = dateValue->month[1];
                date[5] = '.';
                date[6] = dateValue->year[0];
                date[7] = dateValue->year[1];
                date[8] = dateValue->year[2];
                date[9] = dateValue->year[3];
                date[10] = 0;

                ptr[i].ValueCkDate = date;
            }
        }
    }

    *outPtr = ptr;
    return CKR_OK;
}

void AttrValueFromNative_Destroy(AttrValueFromNative* ptr, CK_ULONG ulCount)
{
    LOG_TRACE_ENTERING_TO_FUNCTION();

    CK_ULONG i;
    for (i = 0; i < ulCount; i++)
    {
        void* datePtr = (void*)ptr[i].ValueCkDate;
        if (datePtr != NULL)
        {
            free(datePtr);
        }

        UintArrayData* arrayData = ptr[i].ValueUintArray;
        if (arrayData != NULL)
        {
            uint32_t* innerArray = arrayData->Array.array;
            if (innerArray != NULL)
            {
                free((void*)innerArray);
            }

            free((void*)arrayData);
        }

        AttrTemplateValueFromNative* template = ptr[i].ValueTemplate;
        if (template != NULL)
        {
            if (template->Value.array != NULL)
            {
                AttrValueFromNative_Destroy(template->Value.array, (CK_ULONG) template->Value.length);
            }

            free((void*)template);
        }
    }

    free((void*)ptr);
}

static int CreateMacGeneralParams(MechanismValue* value, CK_MECHANISM_PTR pMechanism)
{
    assert(value != NULL);
    assert(pMechanism != NULL);

    LOG_TRACE_ENTERING_TO_FUNCTION();

    int result = NMRPC_FATAL_ERROR;

    if (pMechanism->ulParameterLen != sizeof(CK_MAC_GENERAL_PARAMS))
    {
        log_message(LOG_LEVEL_ERROR, "Expected CK_MAC_GENERAL_PARAMS in mechanism.");
        return NMRPC_FATAL_ERROR;
    }

    CK_ULONG generalParamsValue = *((CK_ULONG*)pMechanism->pParameter);
    CkP_MacGeneralParams gp;
    gp.Value = (uint32_t)generalParamsValue;

    result = nmrpc_writeAsBinary(&gp, (SerializeFnPtr_t)CkP_MacGeneralParams_Serialize, &value->MechanismParamMp);

    if (result != NMRPC_OK)
    {
        log_message(LOG_LEVEL_ERROR, "Failed call nmrpc_writeAsBinary in %s with result code %i.", __FUNCTION__, result);
    }

    return result;
}

static int CreateRsaPkcsPssParams(MechanismValue* value, CK_MECHANISM_PTR pMechanism)
{
    assert(value != NULL);
    assert(pMechanism != NULL);

    LOG_TRACE_ENTERING_TO_FUNCTION();

    int result = NMRPC_FATAL_ERROR;
    if (pMechanism->ulParameterLen != sizeof(CK_RSA_PKCS_PSS_PARAMS))
    {
        log_message(LOG_LEVEL_ERROR, "Expected CK_RSA_PKCS_PSS_PARAMS in mechanism.");
        return NMRPC_FATAL_ERROR;
    }

    CK_RSA_PKCS_PSS_PARAMS_PTR pssParam = ((CK_RSA_PKCS_PSS_PARAMS_PTR)pMechanism->pParameter);
    CkP_RsaPkcsPssParams ckpPssParam;

    ckpPssParam.HashAlg = (uint32_t)pssParam->hashAlg;
    ckpPssParam.Mgf = (uint32_t)pssParam->mgf;
    ckpPssParam.SLen = (uint32_t)pssParam->sLen;

    result = nmrpc_writeAsBinary(&ckpPssParam, (SerializeFnPtr_t)CkP_RsaPkcsPssParams_Serialize, &value->MechanismParamMp);
    if (result != NMRPC_OK)
    {
        log_message(LOG_LEVEL_ERROR, "Failed call nmrpc_writeAsBinary in %s with result code %i.", __FUNCTION__, result);
    }

    return result;
}

static int CreateKeyDerivationStringData(MechanismValue* value, CK_MECHANISM_PTR pMechanism)
{
    assert(value != NULL);
    assert(pMechanism != NULL);

    LOG_TRACE_ENTERING_TO_FUNCTION();

    int result = NMRPC_FATAL_ERROR;
    if (pMechanism->ulParameterLen != sizeof(CK_KEY_DERIVATION_STRING_DATA))
    {
        log_message(LOG_LEVEL_ERROR, "Expected CK_KEY_DERIVATION_STRING_DATA in mechanism.");
        return NMRPC_FATAL_ERROR;
    }

    CK_KEY_DERIVATION_STRING_DATA_PTR dsd = (CK_KEY_DERIVATION_STRING_DATA_PTR)pMechanism->pParameter;
    CkP_KeyDerivationStringData derivationStringData;
    derivationStringData.Data.data = (uint8_t*)dsd->pData;
    derivationStringData.Data.size = (size_t)dsd->ulLen;

    result = nmrpc_writeAsBinary(&derivationStringData, (SerializeFnPtr_t)CkP_KeyDerivationStringData_Serialize, &value->MechanismParamMp);
    if (result != NMRPC_OK)
    {
        log_message(LOG_LEVEL_ERROR, "Failed call nmrpc_writeAsBinary in %s with result code %i.", __FUNCTION__, result);
    }

    return result;
}

static int CreateAesCbcEncryptDataparams(MechanismValue* value, CK_MECHANISM_PTR pMechanism)
{
    assert(value != NULL);
    assert(pMechanism != NULL);

    LOG_TRACE_ENTERING_TO_FUNCTION();

    int result = NMRPC_FATAL_ERROR;
    if (pMechanism->ulParameterLen != sizeof(CK_AES_CBC_ENCRYPT_DATA_PARAMS))
    {
        log_message(LOG_LEVEL_ERROR, "Expected CK_AES_CBC_ENCRYPT_DATA_PARAMS in mechanism.");
        return NMRPC_FATAL_ERROR;
    }

    CK_AES_CBC_ENCRYPT_DATA_PARAMS_PTR cedp = (CK_AES_CBC_ENCRYPT_DATA_PARAMS_PTR)pMechanism->pParameter;
    Ckp_CkAesCbcEnryptDataParams cbcData = { 0 };
    cbcData.Iv.data = (uint8_t*)cedp->iv;
    cbcData.Iv.size = sizeof(cedp->iv);
    cbcData.Data.data = (uint8_t*)cedp->pData;
    cbcData.Data.size = (size_t)cedp->length;

    result = nmrpc_writeAsBinary(&cbcData, (SerializeFnPtr_t)Ckp_CkAesCbcEnryptDataParams_Serialize, &value->MechanismParamMp);
    if (result != NMRPC_OK)
    {
        log_message(LOG_LEVEL_ERROR, "Failed call nmrpc_writeAsBinary in %s with result code %i.", __FUNCTION__, result);
    }

    return result;
}

static int CreateCamelliaCbcEncryptDataparams(MechanismValue* value, CK_MECHANISM_PTR pMechanism)
{
    assert(value != NULL);
    assert(pMechanism != NULL);

    LOG_TRACE_ENTERING_TO_FUNCTION();

    int result = NMRPC_FATAL_ERROR;
    if (pMechanism->ulParameterLen != sizeof(CK_CAMELLIA_CBC_ENCRYPT_DATA_PARAMS))
    {
        log_message(LOG_LEVEL_ERROR, "Expected CK_CAMELLIA_CBC_ENCRYPT_DATA_PARAMS in mechanism.");
        return NMRPC_FATAL_ERROR;
    }

    CK_CAMELLIA_CBC_ENCRYPT_DATA_PARAMS_PTR cedp = (CK_CAMELLIA_CBC_ENCRYPT_DATA_PARAMS_PTR)pMechanism->pParameter;
    Ckp_CkCamelliaCbcEncryptDataParams cbcData = { 0 };
    cbcData.Iv.data = (uint8_t*)cedp->iv;
    cbcData.Iv.size = sizeof(cedp->iv);
    cbcData.Data.data = (uint8_t*)cedp->pData;
    cbcData.Data.size = (size_t)cedp->length;

    result = nmrpc_writeAsBinary(&cbcData, (SerializeFnPtr_t)Ckp_CkCamelliaCbcEncryptDataParams_Serialize, &value->MechanismParamMp);
    if (result != NMRPC_OK)
    {
        log_message(LOG_LEVEL_ERROR, "Failed call nmrpc_writeAsBinary in %s with result code %i.", __FUNCTION__, result);
    }

    return result;
}

static int CreateConcatenateBaseAndKey(MechanismValue* value, CK_MECHANISM_PTR pMechanism)
{
    assert(value != NULL);
    assert(pMechanism != NULL);

    LOG_TRACE_ENTERING_TO_FUNCTION();

    int result = NMRPC_FATAL_ERROR;

    if (pMechanism->ulParameterLen != sizeof(CK_OBJECT_HANDLE))
    {
        log_message(LOG_LEVEL_ERROR, "Expected CK_OBJECT_HANDLE in mechanism.");
        return NMRPC_FATAL_ERROR;
    }

    CK_OBJECT_HANDLE_PTR handlePtr = (CK_OBJECT_HANDLE_PTR)pMechanism->pParameter;
    CkP_CkObjectHandle handleParams;
    handleParams.Handle = (uint32_t)*handlePtr;

    result = nmrpc_writeAsBinary(&handleParams, (SerializeFnPtr_t)CkP_CkObjectHandle_Serialize, &value->MechanismParamMp);
    if (result != NMRPC_OK)
    {
        log_message(LOG_LEVEL_ERROR, "Failed call nmrpc_writeAsBinary in %s with result code %i.", __FUNCTION__, result);
    }

    return result;
}

static int CreateExtractKeyFromKey(MechanismValue* value, CK_MECHANISM_PTR pMechanism)
{
    assert(value != NULL);
    assert(pMechanism != NULL);

    LOG_TRACE_ENTERING_TO_FUNCTION();

    int result = NMRPC_FATAL_ERROR;
    if (pMechanism->ulParameterLen != sizeof(CK_EXTRACT_PARAMS))
    {
        log_message(LOG_LEVEL_ERROR, "Expected CK_EXTRACT_PARAMS in mechanism.");
        return NMRPC_FATAL_ERROR;
    }

    CK_EXTRACT_PARAMS extractParamsValue = *((CK_EXTRACT_PARAMS*)pMechanism->pParameter);
    CkP_ExtractParams ep;
    ep.Value = (uint32_t)extractParamsValue;

    result = nmrpc_writeAsBinary(&ep, (SerializeFnPtr_t)CkP_ExtractParams_Serialize, &value->MechanismParamMp);
    if (result != NMRPC_OK)
    {
        log_message(LOG_LEVEL_ERROR, "Failed call nmrpc_writeAsBinary in %s with result code %i.", __FUNCTION__, result);
    }

    return result;
}

static int CreateEcdh1DeriveParams(MechanismValue* value, CK_MECHANISM_PTR pMechanism)
{
    assert(value != NULL);
    assert(pMechanism != NULL);

    LOG_TRACE_ENTERING_TO_FUNCTION();

    int result = NMRPC_FATAL_ERROR;
    if (pMechanism->ulParameterLen != sizeof(CK_ECDH1_DERIVE_PARAMS))
    {
        log_message(LOG_LEVEL_ERROR, "Expected CK_ECDH1_DERIVE_PARAMS in mechanism.");
        return NMRPC_FATAL_ERROR;
    }

    CK_ECDH1_DERIVE_PARAMS_PTR deriveParamsPtr = (CK_ECDH1_DERIVE_PARAMS_PTR)pMechanism->pParameter;

    Ckp_CkEcdh1DeriveParams deriveParams;
    Binary sharedData;
    Binary publicData;

    deriveParams.Kdf = (uint32_t)deriveParamsPtr->kdf;
    deriveParams.SharedData = NULL;
    deriveParams.PublicData = NULL;

    if (deriveParamsPtr->pSharedData != NULL)
    {
        sharedData.data = (uint8_t*)deriveParamsPtr->pSharedData;
        sharedData.size = (size_t)deriveParamsPtr->ulSharedDataLen;

        deriveParams.SharedData = &sharedData;
    }

    if (deriveParamsPtr->pPublicData != NULL)
    {
        publicData.data = (uint8_t*)deriveParamsPtr->pPublicData;
        publicData.size = (size_t)deriveParamsPtr->ulPublicDataLen;

        deriveParams.PublicData = &publicData;
    }

    result = nmrpc_writeAsBinary(&deriveParams, (SerializeFnPtr_t)Ckp_CkEcdh1DeriveParams_Serialize, &value->MechanismParamMp);
    if (result != NMRPC_OK)
    {
        log_message(LOG_LEVEL_ERROR, "Failed call nmrpc_writeAsBinary in %s with result code %i.", __FUNCTION__, result);
    }

    return result;
}

static int CreateRawParams(MechanismValue* value, CK_MECHANISM_PTR pMechanism)
{
    assert(value != NULL);
    assert(pMechanism != NULL);

    LOG_TRACE_ENTERING_TO_FUNCTION();

    int result = NMRPC_FATAL_ERROR;
    if (pMechanism->pParameter == NULL)
    {
        log_message(LOG_LEVEL_ERROR, "Expected raw data in this mechanism.");
        return NMRPC_FATAL_ERROR;
    }

    CkP_RawDataParams rawData;
    rawData.Value.data = (uint8_t*)pMechanism->pParameter;
    rawData.Value.size = (size_t)pMechanism->ulParameterLen;

    result = nmrpc_writeAsBinary(&rawData, (SerializeFnPtr_t)CkP_RawDataParams_Serialize, &value->MechanismParamMp);
    if (result != NMRPC_OK)
    {
        log_message(LOG_LEVEL_ERROR, "Failed call nmrpc_writeAsBinary in %s with result code %i.", __FUNCTION__, result);
    }

    return result;
}

static int CreateAesCtrParams(MechanismValue* value, CK_MECHANISM_PTR pMechanism)
{
    assert(value != NULL);
    assert(pMechanism != NULL);

    LOG_TRACE_ENTERING_TO_FUNCTION();

    int result = NMRPC_FATAL_ERROR;
    if (pMechanism->ulParameterLen != sizeof(CK_AES_CTR_PARAMS))
    {
        log_message(LOG_LEVEL_ERROR, "Excepted CK_AES_CTR_PARAMS in mechanism.");
        return NMRPC_FATAL_ERROR;
    }

    CK_AES_CTR_PARAMS_PTR deriveParamsPtr = (CK_AES_CTR_PARAMS_PTR)pMechanism->pParameter;

    Ckp_CkAesCtrParams deriveParams = { 0 };
    deriveParams.CounterBits = (uint32_t)deriveParamsPtr->ulCounterBits;
    deriveParams.Cb.size = sizeof(deriveParamsPtr->cb);
    deriveParams.Cb.data = deriveParamsPtr->cb;

    result = nmrpc_writeAsBinary(&deriveParams, (SerializeFnPtr_t)Ckp_CkAesCtrParams_Serialize, &value->MechanismParamMp);
    if (result != NMRPC_OK)
    {
        log_message(LOG_LEVEL_ERROR, "Failed call nmrpc_writeAsBinary in %s with result code %i.", __FUNCTION__, result);;
    }

    return result;
}

static int CreateGcmParams(MechanismValue* value, CK_MECHANISM_PTR pMechanism)
{
    assert(value != NULL);
    assert(pMechanism != NULL);

    LOG_TRACE_ENTERING_TO_FUNCTION();

    int result = NMRPC_FATAL_ERROR;
    if (pMechanism->ulParameterLen != sizeof(CK_GCM_PARAMS))
    {
        log_message(LOG_LEVEL_ERROR, "Expected CK_GCM_PARAMS in mechanism.");
        return NMRPC_FATAL_ERROR;
    }

    CK_GCM_PARAMS_PTR gcmParams = (CK_GCM_PARAMS_PTR)pMechanism->pParameter;

    Ckp_CkGcmParams gcmDerivedParams;
    Binary ivData;
    Binary aadData;

    gcmDerivedParams.Iv = NULL;
    gcmDerivedParams.Aad = NULL;
    gcmDerivedParams.IvBits = (uint32_t)gcmParams->ulIvBits;
    gcmDerivedParams.TagBits = (uint32_t)gcmParams->ulTagBits;

    if (gcmParams->pIv != NULL)
    {
        ivData.data = (uint8_t*)gcmParams->pIv;
        ivData.size = (size_t)gcmParams->ulIvLen;

        gcmDerivedParams.Iv = &ivData;
    }

    if (gcmParams->pAAD != NULL)
    {
        aadData.data = (uint8_t*)gcmParams->pAAD;
        aadData.size = (size_t)gcmParams->ulAADLen;

        gcmDerivedParams.Aad = &aadData;
    }

    result = nmrpc_writeAsBinary(&gcmDerivedParams, (SerializeFnPtr_t)Ckp_CkGcmParams_Serialize, &value->MechanismParamMp);
    if (result != NMRPC_OK)
    {
        log_message(LOG_LEVEL_ERROR, "Failed call nmrpc_writeAsBinary in %s with result code %i.", __FUNCTION__, result);
    }

    return result;
}

static int CreateCcmParams(MechanismValue* value, CK_MECHANISM_PTR pMechanism)
{
    assert(value != NULL);
    assert(pMechanism != NULL);

    LOG_TRACE_ENTERING_TO_FUNCTION();

    int result = NMRPC_FATAL_ERROR;
    if (pMechanism->ulParameterLen != sizeof(CK_CCM_PARAMS))
    {
        log_message(LOG_LEVEL_ERROR, "Expected CK_CCM_PARAMS in mechanism.");
        return NMRPC_FATAL_ERROR;
    }

    CK_CCM_PARAMS_PTR ccmParams = (CK_CCM_PARAMS_PTR)pMechanism->pParameter;

    Ckp_CkCcmParams ccmDerivedParams;
    Binary nonceData;
    Binary aadData;

    ccmDerivedParams.DataLen = (uint32_t)ccmParams->ulDataLen;
    ccmDerivedParams.Nonce = NULL;
    ccmDerivedParams.Aad = NULL;
    ccmDerivedParams.MacLen = (uint32_t)ccmParams->ulMACLen;

    if (ccmParams->pNonce != NULL)
    {
        nonceData.data = (uint8_t*)ccmParams->pNonce;
        nonceData.size = (size_t)ccmParams->ulNonceLen;

        ccmDerivedParams.Nonce = &nonceData;
    }

    if (ccmParams->pAAD != NULL)
    {
        aadData.data = (uint8_t*)ccmParams->pAAD;
        aadData.size = (size_t)ccmParams->ulAADLen;

        ccmDerivedParams.Aad = &aadData;
    }

    result = nmrpc_writeAsBinary(&ccmDerivedParams, (SerializeFnPtr_t)Ckp_CkCcmParams_Serialize, &value->MechanismParamMp);
    if (result != NMRPC_OK)
    {
        log_message(LOG_LEVEL_ERROR, "Failed call nmrpc_writeAsBinary in %s with result code %i.", __FUNCTION__, result);
    }

    return result;
}

static int CreateRsaPkcsOaepParams(MechanismValue* value, CK_MECHANISM_PTR pMechanism)
{
    assert(value != NULL);
    assert(pMechanism != NULL);

    LOG_TRACE_ENTERING_TO_FUNCTION();

    int result = NMRPC_FATAL_ERROR;
    if (pMechanism->ulParameterLen != sizeof(CK_RSA_PKCS_OAEP_PARAMS))
    {
        log_message(LOG_LEVEL_ERROR, "Expected CK_RSA_PKCS_OAEP_PARAMS in mechanism.");
        return NMRPC_FATAL_ERROR;
    }

    CK_RSA_PKCS_OAEP_PARAMS_PTR oaepParams = (CK_RSA_PKCS_OAEP_PARAMS_PTR)pMechanism->pParameter;

    Ckp_CkRsaPkcsOaepParams oaepDerivedParams;
    Binary sourceData;

    oaepDerivedParams.HashAlg = (uint32_t)oaepParams->hashAlg;
    oaepDerivedParams.Mgf = (uint32_t)oaepParams->mgf;
    oaepDerivedParams.Source = (uint32_t)oaepParams->source;
    oaepDerivedParams.SourceData = NULL;

    if (oaepParams->pSourceData != NULL)
    {
        sourceData.data = (uint8_t*)oaepParams->pSourceData;
        sourceData.size = (size_t)oaepParams->ulSourceDataLen;

        oaepDerivedParams.SourceData = &sourceData;
    }

    result = nmrpc_writeAsBinary(&oaepDerivedParams, (SerializeFnPtr_t)Ckp_CkRsaPkcsOaepParams_Serialize, &value->MechanismParamMp);
    if (result != NMRPC_OK)
    {
        log_message(LOG_LEVEL_ERROR, "Failed call nmrpc_writeAsBinary in %s with result code %i.", __FUNCTION__, result);
    }

    return result;
}

static int CreateChacha20Params(MechanismValue* value, CK_MECHANISM_PTR pMechanism)
{
    assert(value != NULL);
    assert(pMechanism != NULL);

    LOG_TRACE_ENTERING_TO_FUNCTION();

    int result = NMRPC_FATAL_ERROR;

    if (pMechanism->ulParameterLen != sizeof(CK_CHACHA20_PARAMS))
    {
        log_message(LOG_LEVEL_ERROR, "Expected CK_CHACHA20_PARAMS in mechanism.");
        return NMRPC_FATAL_ERROR;
    }

    CK_CHACHA20_PARAMS_PTR chaCha20Params = (CK_CHACHA20_PARAMS_PTR)pMechanism->pParameter;
    Ckp_CkChaCha20Params chaCha20DeriveParams = { 0 };

    if (chaCha20Params->pNonce == NULL && chaCha20Params->ulNonceBits != 0)
    {
        log_message(LOG_LEVEL_ERROR, "Nonce value in CK_CHACHA20_PARAMS_PTR is NULL and ulNonceBits is not zero.");
        return NMRPC_FATAL_ERROR;
    }

    chaCha20DeriveParams.BlockCounterUpper = 0;
    chaCha20DeriveParams.BlockCounterLower = 0;
    chaCha20DeriveParams.BlockCounterBits = (uint32_t)chaCha20Params->blockCounterBits;
    chaCha20DeriveParams.BlockCounterIsSet = false;
    chaCha20DeriveParams.Nonce.data = (uint8_t*)chaCha20Params->pNonce;
    chaCha20DeriveParams.Nonce.size = (size_t)(chaCha20Params->ulNonceBits / 8);

    if (chaCha20Params->pBlockCounter == NULL)
    {
        log_message(LOG_LEVEL_TRACE, "pBlockCounter value in CK_CHACHA20_PARAMS_PTR is NULL");
        chaCha20DeriveParams.BlockCounterIsSet = false;
    }
    else
    {
        chaCha20DeriveParams.BlockCounterIsSet = true;
        if (chaCha20Params->blockCounterBits == 32)
        {
            uint32_t blockCounterValue = *((uint32_t*)chaCha20Params->pBlockCounter);
            chaCha20DeriveParams.BlockCounterUpper = 0;
            chaCha20DeriveParams.BlockCounterLower = blockCounterValue;
        }

        if (chaCha20Params->blockCounterBits == 64)
        {
            uint64_t blockCounterValue = *((uint64_t*)chaCha20Params->pBlockCounter);
            chaCha20DeriveParams.BlockCounterUpper = (uint32_t)((blockCounterValue >> 32) & 0xFFFFFFFF);
            chaCha20DeriveParams.BlockCounterLower = (uint32_t)(blockCounterValue & 0xFFFFFFFF);
        }
    }

    result = nmrpc_writeAsBinary(&chaCha20DeriveParams, (SerializeFnPtr_t)Ckp_CkChaCha20Params_Serialize, &value->MechanismParamMp);
    if (result != NMRPC_OK)
    {
        log_message(LOG_LEVEL_ERROR, "Failed call nmrpc_writeAsBinary in %s with result code %i.", __FUNCTION__, result);
    }

    return result;
}

static int CreateSalsa20Params(MechanismValue* value, CK_MECHANISM_PTR pMechanism)
{
    assert(value != NULL);
    assert(pMechanism != NULL);

    LOG_TRACE_ENTERING_TO_FUNCTION();

    int result = NMRPC_FATAL_ERROR;
    if (pMechanism->ulParameterLen != sizeof(CK_SALSA20_PARAMS))
    {
        log_message(LOG_LEVEL_ERROR, "Expected CK_SALSA20_PARAMS in mechanism.");
        return NMRPC_FATAL_ERROR;
    }

    CK_SALSA20_PARAMS_PTR salsa20Params = (CK_SALSA20_PARAMS_PTR)pMechanism->pParameter;
    Ckp_CkSalsa20Params salsa20DeriveParams = { 0 };

    if (salsa20Params->pNonce == NULL)
    {
        log_message(LOG_LEVEL_ERROR, "Nonce value in CK_SALSA20_PARAMS_PTR is NULL.");
        return NMRPC_FATAL_ERROR;
    }

    salsa20DeriveParams.BlockCounter = 0;
    salsa20DeriveParams.BlockCounterIsSet = false;
    salsa20DeriveParams.Nonce.data = (uint8_t*)salsa20Params->pNonce;
    salsa20DeriveParams.Nonce.size = (size_t)(salsa20Params->ulNonceBits / 8);

    if (salsa20Params->pBlockCounter == NULL)
    {
        log_message(LOG_LEVEL_TRACE, "pBlockCounter value in CK_SALSA20_PARAMS_PTR is NULL");
        salsa20DeriveParams.BlockCounterIsSet = false;
    }
    else
    {
        salsa20DeriveParams.BlockCounterIsSet = true;
        salsa20DeriveParams.BlockCounter = *((uint64_t*)salsa20Params->pBlockCounter);
    }

    result = nmrpc_writeAsBinary(&salsa20DeriveParams, (SerializeFnPtr_t)Ckp_CkSalsa20Params_Serialize, &value->MechanismParamMp);
    if (result != NMRPC_OK)
    {
        log_message(LOG_LEVEL_ERROR, "Failed call nmrpc_writeAsBinary in %s with result code %i.", __FUNCTION__, result);
    }

    return result;
}

static int CreateSalsa20Poly1305Params(MechanismValue* value, CK_MECHANISM_PTR pMechanism)
{
    assert(value != NULL);
    assert(pMechanism != NULL);

    LOG_TRACE_ENTERING_TO_FUNCTION();

    int result = NMRPC_FATAL_ERROR;
    if (pMechanism->ulParameterLen != sizeof(CK_SALSA20_CHACHA20_POLY1305_PARAMS))
    {
        log_message(LOG_LEVEL_ERROR, "Expected CK_SALSA20_CHACHA20_POLY1305_PARAMS in mechanism.");
        return NMRPC_FATAL_ERROR;
    }

    CK_SALSA20_CHACHA20_POLY1305_PARAMS_PTR salsa20Chacha20Poly1305Params = (CK_SALSA20_CHACHA20_POLY1305_PARAMS_PTR)pMechanism->pParameter;
    Ckp_CkSalsa20ChaCha20Poly1305Params salsa20Chacha20Poly1305Derivedparams = { 0 };

    if (salsa20Chacha20Poly1305Params->pNonce == NULL || salsa20Chacha20Poly1305Params->ulNonceLen == 0)
    {
        log_message(LOG_LEVEL_ERROR, "Nonce value in CK_SALSA20_CHACHA20_POLY1305_PARAMS_PTR is NULL or ulNonceLen is not zero.");
        return NMRPC_FATAL_ERROR;
    }

    Binary aadData;

    salsa20Chacha20Poly1305Derivedparams.Nonce.data = (uint8_t*)salsa20Chacha20Poly1305Params->pNonce;
    salsa20Chacha20Poly1305Derivedparams.Nonce.size = (size_t)salsa20Chacha20Poly1305Params->ulNonceLen;
    salsa20Chacha20Poly1305Derivedparams.AadData = NULL;
    if (salsa20Chacha20Poly1305Params->pAAD != NULL)
    {
        aadData.data = (uint8_t*)salsa20Chacha20Poly1305Params->pAAD;
        aadData.size = (size_t)salsa20Chacha20Poly1305Params->ulAADLen;
        salsa20Chacha20Poly1305Derivedparams.AadData = &aadData;
    }

    result = nmrpc_writeAsBinary(&salsa20Chacha20Poly1305Derivedparams, (SerializeFnPtr_t)Ckp_CkSalsa20ChaCha20Poly1305Params_Serialize, &value->MechanismParamMp);
    if (result != NMRPC_OK)
    {
        log_message(LOG_LEVEL_ERROR, "Failed call nmrpc_writeAsBinary in %s with result code %i.", __FUNCTION__, result);
    }

    return result;
}

static int CreateEddsaParams(MechanismValue* value, CK_MECHANISM_PTR pMechanism)
{
    assert(value != NULL);
    assert(pMechanism != NULL);

    LOG_TRACE_ENTERING_TO_FUNCTION();

    int result = NMRPC_FATAL_ERROR;
    if (pMechanism->ulParameterLen != sizeof(CK_EDDSA_PARAMS))
    {
        log_message(LOG_LEVEL_ERROR, "Expected CK_EDDSA_PARAMS in mechanism.");
        return NMRPC_FATAL_ERROR;
    }

    CK_EDDSA_PARAMS_PTR eddsaParams = (CK_EDDSA_PARAMS_PTR)pMechanism->pParameter;
    Ckp_CkEddsaParams eddsaParamsDerivedparams = { 0 };
    Binary contextData;

    eddsaParamsDerivedparams.PhFlag = (bool)eddsaParams->phFlag;
    eddsaParamsDerivedparams.ContextData = NULL;
    if (eddsaParams->pContextData != NULL)
    {
        contextData.data = (uint8_t*)eddsaParams->pContextData;
        contextData.size = (size_t)eddsaParams->ulContextDataLen;
        eddsaParamsDerivedparams.ContextData = &contextData;
    }

    result = nmrpc_writeAsBinary(&eddsaParamsDerivedparams, (SerializeFnPtr_t)Ckp_CkEddsaParams_Serialize, &value->MechanismParamMp);
    if (result != NMRPC_OK)
    {
        log_message(LOG_LEVEL_ERROR, "Failed call nmrpc_writeAsBinary in %s with result code %i.", __FUNCTION__, result);
    }

    return result;
}

static int CreateSignAdditionalContextParams(MechanismValue* value, CK_MECHANISM_PTR pMechanism)
{
    assert(value != NULL);
    assert(pMechanism != NULL);

    LOG_TRACE_ENTERING_TO_FUNCTION();

    int result = NMRPC_FATAL_ERROR;

    if (pMechanism->ulParameterLen != sizeof(CK_SIGN_ADDITIONAL_CONTEXT))
    {
        log_message(LOG_LEVEL_ERROR, "Expected CK_SIGN_ADDITIONAL_CONTEXT in mechanism.");
        return NMRPC_FATAL_ERROR;
    }

    CK_SIGN_ADDITIONAL_CONTEXT* signAdditionalContext = (CK_SIGN_ADDITIONAL_CONTEXT*)pMechanism->pParameter;
    Ckp_CkSignAdditionalContext signAdditionalContextParameters = { 0 };
    Binary context;

    signAdditionalContextParameters.HedgeVariant = (uint32_t)signAdditionalContext->hedgeVariant;
    signAdditionalContextParameters.Context = NULL;
    if (signAdditionalContext->pContext != NULL)
    {
        context.data = (uint8_t*)signAdditionalContext->pContext;
        context.size = (size_t)signAdditionalContext->ulContextLen;
        signAdditionalContextParameters.Context = &context;
    }

    result = nmrpc_writeAsBinary(&signAdditionalContextParameters, (SerializeFnPtr_t)Ckp_CkSignAdditionalContext_Serialize, &value->MechanismParamMp);
    if (result != NMRPC_OK)
    {
        log_message(LOG_LEVEL_ERROR, "Failed call nmrpc_writeAsBinary in %s with result code %i.", __FUNCTION__, result);
    }

    return result;
}

static int CreateHashSignAdditionalContextParams(MechanismValue* value, CK_MECHANISM_PTR pMechanism)
{
    assert(value != NULL);
    assert(pMechanism != NULL);

    LOG_TRACE_ENTERING_TO_FUNCTION();

    int result = NMRPC_FATAL_ERROR;

    if (pMechanism->ulParameterLen != sizeof(CK_HASH_SIGN_ADDITIONAL_CONTEXT))
    {
        log_message(LOG_LEVEL_ERROR, "Expected CK_HASH_SIGN_ADDITIONAL_CONTEXT in mechanism.");
        return NMRPC_FATAL_ERROR;
    }

    CK_HASH_SIGN_ADDITIONAL_CONTEXT* hashSignAdditionalContext = (CK_HASH_SIGN_ADDITIONAL_CONTEXT*)pMechanism->pParameter;
    Ckp_CkHashSignAdditionalContext hashSignAdditionalContextParameters = { 0 };
    Binary context;

    hashSignAdditionalContextParameters.HedgeVariant = (uint32_t)hashSignAdditionalContext->hedgeVariant;
    hashSignAdditionalContextParameters.Context = NULL;
    if (hashSignAdditionalContext->pContext != NULL)
    {
        context.data = (uint8_t*)hashSignAdditionalContext->pContext;
        context.size = (size_t)hashSignAdditionalContext->ulContextLen;
        hashSignAdditionalContextParameters.Context = &context;
    }

    hashSignAdditionalContextParameters.Hash = (uint32_t)hashSignAdditionalContext->hash;

    result = nmrpc_writeAsBinary(&hashSignAdditionalContextParameters, (SerializeFnPtr_t)Ckp_CkHashSignAdditionalContext_Serialize, &value->MechanismParamMp);
    if (result != NMRPC_OK)
    {
        log_message(LOG_LEVEL_ERROR, "Failed call nmrpc_writeAsBinary in %s with result code %i.", __FUNCTION__, result);
    }

    return result;
}

static int CreateHkdfParams(MechanismValue* value, CK_MECHANISM_PTR pMechanism)
{
    assert(value != NULL);
    assert(pMechanism != NULL);

    LOG_TRACE_ENTERING_TO_FUNCTION();

    int result = NMRPC_FATAL_ERROR;

    if (pMechanism->ulParameterLen != sizeof(CK_HKDF_PARAMS))
    {
        log_message(LOG_LEVEL_ERROR, "Expected CK_HKDF_PARAMS in mechanism.");
        return NMRPC_FATAL_ERROR;
    }

    CK_HKDF_PARAMS* hkdfparams = (CK_HKDF_PARAMS*)pMechanism->pParameter;
    Ckp_CkHkdfParams ckHkdfParams = { 0 };
    Binary salt = { 0 };
    Binary info = { 0 };

    ckHkdfParams.Extract = (bool)hkdfparams->bExtract;
    ckHkdfParams.Expand = (bool)hkdfparams->bExpand;
    ckHkdfParams.HashMechanism = (uint32_t)hkdfparams->prfHashMechanism;
    ckHkdfParams.SaltType = (uint32_t)hkdfparams->ulSaltType;
    ckHkdfParams.SaltKey = (uint32_t)hkdfparams->hSaltKey;

    if (hkdfparams->pSalt != NULL)
    {
        salt.data = (uint8_t*)hkdfparams->pSalt;
        salt.size = (size_t)hkdfparams->ulSaltLen;
        ckHkdfParams.Salt = &salt;
    }

    if (hkdfparams->pInfo != NULL)
    {
        info.data = (uint8_t*)hkdfparams->pInfo;
        info.size = (size_t)hkdfparams->ulInfoLen;
        ckHkdfParams.Info = &info;
    }

    result = nmrpc_writeAsBinary(&ckHkdfParams, (SerializeFnPtr_t)Ckp_CkHkdfParams_Serialize, &value->MechanismParamMp);
    if (result != NMRPC_OK)
    {
        log_message(LOG_LEVEL_ERROR, "Failed call nmrpc_writeAsBinary in %s with result code %i.", __FUNCTION__, result);
    }

    return result;
}

static int FillPrfDataParams(CK_PRF_DATA_PARAM_PTR pDataParams, CK_ULONG ulDataParamsCount, Ckp_CkSp800_108PrfDataParams** paramArrayPtrOutPtr)
{
    assert(pDataParams != NULL);
    assert(paramArrayPtrOutPtr != NULL);

    *paramArrayPtrOutPtr = NULL;
    Ckp_CkSp800_108PrfDataParams* paramArrayPtr = NULL;
    paramArrayPtr = (Ckp_CkSp800_108PrfDataParams*)malloc(ulDataParamsCount * sizeof(Ckp_CkSp800_108PrfDataParams));
    if (paramArrayPtr == NULL)
    {
        log_message(LOG_LEVEL_ERROR, "Malloc return null in FillPrfDataParams");
        return NMRPC_FATAL_ERROR;
    }

    memset(paramArrayPtr, 0, ulDataParamsCount * sizeof(Ckp_CkSp800_108PrfDataParams));

    CK_ULONG i;
    for (i = 0; i < ulDataParamsCount; i++)
    {
        Ckp_CkSp800_108PrfDataParams* ptr = &paramArrayPtr[i];
        CK_PRF_DATA_PARAM* ptrData = &(pDataParams[i]);

        switch (ptrData->type)
        {
        case CK_SP800_108_ITERATION_VARIABLE:
            ptr->Type = CK_SP800_108_ITERATION_VARIABLE;
            if (ptrData->pValue == NULL && ptrData->ulValueLen == 0)
            {
                ptr->IsNull = true;
                break;
            }

            if (ptrData->pValue == NULL || ptrData->ulValueLen != sizeof(CK_SP800_108_COUNTER_FORMAT))
            {
                free(paramArrayPtr);
                log_message(LOG_LEVEL_ERROR, "Invalid pValue or ulValueLen for data param %s in %s", "CK_SP800_108_ITERATION_VARIABLE", __FUNCTION__);
                return NMRPC_BAD_ARGUMENT;
            }

            CK_SP800_108_COUNTER_FORMAT* icf = (CK_SP800_108_COUNTER_FORMAT*)ptrData->pValue;
            if (icf->ulWidthInBits == 0)
            {
                free(paramArrayPtr);
                log_message(LOG_LEVEL_ERROR, "Invalid width for data param %s in %s", "CK_SP800_108_ITERATION_VARIABLE", __FUNCTION__);
                return NMRPC_BAD_ARGUMENT;
            }

            ptr->LittleEndian = (bool)icf->bLittleEndian;
            ptr->WidthInBits = (uint32_t)icf->ulWidthInBits;
            break;

        case CK_SP800_108_COUNTER:
            ptr->Type = CK_SP800_108_COUNTER;
            if (ptrData->ulValueLen != sizeof(CK_SP800_108_COUNTER_FORMAT))
            {
                free(paramArrayPtr);
                log_message(LOG_LEVEL_ERROR, "Invalid ulValueLen for data param %s in %s", "CK_SP800_108_COUNTER", __FUNCTION__);
                return NMRPC_BAD_ARGUMENT;
            }

            if (ptrData->pValue == NULL)
            {
                free(paramArrayPtr);
                log_message(LOG_LEVEL_ERROR, "Invalid pValue for data param %s in %s", "CK_SP800_108_COUNTER_FORMAT", __FUNCTION__);
                return NMRPC_BAD_ARGUMENT;
            }

            CK_SP800_108_COUNTER_FORMAT* cf = (CK_SP800_108_COUNTER_FORMAT*)ptrData->pValue;
            ptr->LittleEndian = (bool)cf->bLittleEndian;
            ptr->WidthInBits = (uint32_t)cf->ulWidthInBits;
            break;

        case CK_SP800_108_BYTE_ARRAY:
            if (ptrData->ulValueLen > 0 && ptrData->pValue == NULL)
            {
                free(paramArrayPtr);
                log_message(LOG_LEVEL_ERROR, "Invalid pValue and ulValueLen for data param %s in %s, ulValueLen>0 and pValue!=NULL", "CK_SP800_108_BYTE_ARRAY", __FUNCTION__);
                return NMRPC_BAD_ARGUMENT;
            }

            ptr->Type = CK_SP800_108_BYTE_ARRAY;
            ptr->Value.data = ptrData->pValue;
            ptr->Value.size = (size_t)ptrData->ulValueLen;
            break;

        case CK_SP800_108_KEY_HANDLE:
            ptr->Type = CK_SP800_108_KEY_HANDLE;
            if (ptrData->ulValueLen != sizeof(CK_OBJECT_HANDLE))
            {
                free(paramArrayPtr);
                log_message(LOG_LEVEL_ERROR, "Invalid ulValueLen for data param %s in %s", "CK_SP800_108_KEY_HANDLE", __FUNCTION__);
                return NMRPC_BAD_ARGUMENT;
            }

            if (ptrData->pValue == NULL)
            {
                free(paramArrayPtr);
                log_message(LOG_LEVEL_ERROR, "Invalid pValue for data param %s in %s", "CK_SP800_108_KEY_HANDLE", __FUNCTION__);
                return NMRPC_BAD_ARGUMENT;
            }

            ptr->KeyHandle = (uint32_t)(*((uint32_t*)ptrData->pValue));
            break;

        case CK_SP800_108_DKM_LENGTH:
            ptr->Type = CK_SP800_108_DKM_LENGTH;
            if (ptrData->ulValueLen != sizeof(CK_SP800_108_DKM_LENGTH_FORMAT))
            {
                free(paramArrayPtr);
                log_message(LOG_LEVEL_ERROR, "Invalid ulValueLen for data param %s in %s", "CK_SP800_108_DKM_LENGTH", __FUNCTION__);
                return NMRPC_BAD_ARGUMENT;
            }

            if (ptrData->pValue == NULL)
            {
                free(paramArrayPtr);
                log_message(LOG_LEVEL_ERROR, "Invalid pValue for data param %s in %s", "CK_SP800_108_DKM_LENGTH", __FUNCTION__);
                return NMRPC_BAD_ARGUMENT;
            }

            CK_SP800_108_DKM_LENGTH_FORMAT* lmf = (CK_SP800_108_DKM_LENGTH_FORMAT*)ptrData->pValue;
            ptr->LittleEndian = (bool)lmf->bLittleEndian;
            ptr->WidthInBits = (uint32_t)lmf->ulWidthInBits;
            ptr->LengthMethod = (uint32_t)lmf->dkmLengthMethod;
            break;

        default:

            free(paramArrayPtr);
            log_message(LOG_LEVEL_ERROR, "Invalid type for data param on index %i (value %i) in function %s", (int)i, (int)ptrData->type, __FUNCTION__);
            return NMRPC_BAD_ARGUMENT;
        }
    }

    *paramArrayPtrOutPtr = paramArrayPtr;
    return NMRPC_OK;
}

static int CreateCkSp800_108KdfParams(MechanismValue* value, CK_MECHANISM_PTR pMechanism)
{
    assert(value != NULL);
    assert(pMechanism != NULL);

    LOG_TRACE_ENTERING_TO_FUNCTION();

    int result = NMRPC_FATAL_ERROR;

    if (pMechanism->ulParameterLen != sizeof(CK_SP800_108_KDF_PARAMS))
    {
        log_message(LOG_LEVEL_ERROR, "Expected CK_SP800_108_KDF_PARAMS in mechanism.");
        return NMRPC_FATAL_ERROR;
    }

    CK_SP800_108_KDF_PARAMS* kdfparams = (CK_SP800_108_KDF_PARAMS*)pMechanism->pParameter;
    Ckp_CkSp800_108KdfParams ckSp800_108KdfParams = { 0 };

    ckSp800_108KdfParams.PrfType = (uint32_t)kdfparams->prfType;

    //TODO AdditionalDerivedKeys implementation
    ckSp800_108KdfParams.AdditionalDerivedKeysCount = (uint32_t)kdfparams->ulAdditionalDerivedKeys;

    Ckp_CkSp800_108PrfDataParams* paramArrayPtr = NULL;
    if (kdfparams->ulNumberOfDataParams > 0)
    {
        result = FillPrfDataParams(kdfparams->pDataParams, kdfparams->ulNumberOfDataParams, &paramArrayPtr);
        if (result == NMRPC_OK)
        {
            ckSp800_108KdfParams.DataParams.array = paramArrayPtr;
            ckSp800_108KdfParams.DataParams.length = (size_t)kdfparams->ulNumberOfDataParams;
        }
        else
        {
            if (paramArrayPtr != NULL)
            {
                free(paramArrayPtr);
            }

            return result;
        }
    }

    result = nmrpc_writeAsBinary(&ckSp800_108KdfParams, (SerializeFnPtr_t)Ckp_CkSp800_108KdfParams_Serialize, &value->MechanismParamMp);
    if (result != NMRPC_OK)
    {
        log_message(LOG_LEVEL_ERROR, "Failed call nmrpc_writeAsBinary in %s with result code %i.", __FUNCTION__, result);
    }

    if (paramArrayPtr != NULL)
    {
        free(paramArrayPtr);
    }

    return result;
}

static int CreateCkSp800_108FeedbackKdfParams(MechanismValue* value, CK_MECHANISM_PTR pMechanism)
{
    assert(value != NULL);
    assert(pMechanism != NULL);

    LOG_TRACE_ENTERING_TO_FUNCTION();

    int result = NMRPC_FATAL_ERROR;

    if (pMechanism->ulParameterLen != sizeof(CK_SP800_108_FEEDBACK_KDF_PARAMS))
    {
        log_message(LOG_LEVEL_ERROR, "Expected CK_SP800_108_FEEDBACK_KDF_PARAMS in mechanism.");
        return NMRPC_FATAL_ERROR;
    }

    CK_SP800_108_FEEDBACK_KDF_PARAMS* kdfparams = (CK_SP800_108_FEEDBACK_KDF_PARAMS*)pMechanism->pParameter;
    Ckp_Ck800_108FeedbackKdfParams ckSp800_108FeedbackKdfParams = { 0 };

    if (kdfparams->ulIVLen > 0 && kdfparams->pIV == NULL)
    {
        log_message(LOG_LEVEL_ERROR, "Invalid parameter ulIVLen and pIV in CK_SP800_108_FEEDBACK_KDF_PARAMS.");
        return NMRPC_FATAL_ERROR;
    }

    ckSp800_108FeedbackKdfParams.PrfType = (uint32_t)kdfparams->prfType;
    ckSp800_108FeedbackKdfParams.Iv.data = kdfparams->pIV;
    ckSp800_108FeedbackKdfParams.Iv.size = (size_t)kdfparams->ulIVLen;

    //TODO AdditionalDerivedKeys implementation
    ckSp800_108FeedbackKdfParams.AdditionalDerivedKeysCount = (uint32_t)kdfparams->ulAdditionalDerivedKeys;

    Ckp_CkSp800_108PrfDataParams* paramArrayPtr = NULL;
    if (kdfparams->ulNumberOfDataParams > 0)
    {
        result = FillPrfDataParams(kdfparams->pDataParams, kdfparams->ulNumberOfDataParams, &paramArrayPtr);
        if (result == NMRPC_OK)
        {
            ckSp800_108FeedbackKdfParams.DataParams.array = paramArrayPtr;
            ckSp800_108FeedbackKdfParams.DataParams.length = (size_t)kdfparams->ulNumberOfDataParams;
        }
        else
        {
            if (paramArrayPtr != NULL)
            {
                free(paramArrayPtr);
            }

            return result;
        }
    }

    result = nmrpc_writeAsBinary(&ckSp800_108FeedbackKdfParams, (SerializeFnPtr_t)Ckp_Ck800_108FeedbackKdfParams_Serialize, &value->MechanismParamMp);
    if (result != NMRPC_OK)
    {
        log_message(LOG_LEVEL_ERROR, "Failed call nmrpc_writeAsBinary in %s with result code %i.", __FUNCTION__, result);
    }

    if (paramArrayPtr != NULL)
    {
        free(paramArrayPtr);
    }

    return result;
}

static int CreateCkp_CkPkcs5Pbkd2Params2(MechanismValue* value, CK_MECHANISM_PTR pMechanism)
{
    assert(value != NULL);
    assert(pMechanism != NULL);

    LOG_TRACE_ENTERING_TO_FUNCTION();

    int result = NMRPC_FATAL_ERROR;

    if (pMechanism->ulParameterLen != sizeof(CK_PKCS5_PBKD2_PARAMS2))
    {
        log_message(LOG_LEVEL_ERROR, "Expected CK_PKCS5_PBKD2_PARAMS2 in mechanism.");
        return NMRPC_FATAL_ERROR;
    }

    CK_PKCS5_PBKD2_PARAMS2* pbkdf2params = (CK_PKCS5_PBKD2_PARAMS2*)pMechanism->pParameter;
    Ckp_CkPkcs5Pbkd2Params2 ckPkcs5Pbkd2Params2 = { 0 };

    Binary saltSourceData = { 0 };
    Binary prfData = { 0 };
    Binary passwordUtf8 = { 0 };

    ckPkcs5Pbkd2Params2.SaltSource = (uint32_t)pbkdf2params->saltSource;

    if (pbkdf2params->pSaltSourceData != NULL)
    {
        saltSourceData.data = (uint8_t*)pbkdf2params->pSaltSourceData;
        saltSourceData.size = (size_t)pbkdf2params->ulSaltSourceDataLen;

        ckPkcs5Pbkd2Params2.SaltSourceData = &saltSourceData;
    }

    ckPkcs5Pbkd2Params2.Iterations = (uint64_t)pbkdf2params->iterations;
    ckPkcs5Pbkd2Params2.Prf = (uint32_t)pbkdf2params->prf;

    if (pbkdf2params->pPrfData != NULL)
    {
        prfData.data = (uint8_t*)pbkdf2params->pPrfData;
        prfData.size = (size_t)pbkdf2params->ulPrfDataLen;

        ckPkcs5Pbkd2Params2.PrfData = &prfData;
    }

    if (pbkdf2params->pPassword != NULL)
    {
        passwordUtf8.data = (uint8_t*)pbkdf2params->pPassword;
        passwordUtf8.size = (size_t)pbkdf2params->ulPasswordLen;
        ckPkcs5Pbkd2Params2.PasswordUtf8 = &passwordUtf8;
    }

    result = nmrpc_writeAsBinary(&ckPkcs5Pbkd2Params2, (SerializeFnPtr_t)Ckp_CkPkcs5Pbkd2Params2_Serialize, &value->MechanismParamMp);
    if (result != NMRPC_OK)
    {
        log_message(LOG_LEVEL_ERROR, "Failed call nmrpc_writeAsBinary in %s with result code %i.", __FUNCTION__, result);
    }

    return result;
}

int MechanismValue_Create(MechanismValue* value, CK_MECHANISM_PTR pMechanism)
{
    assert(value != NULL);
    assert(pMechanism != NULL);

    LOG_TRACE_ENTERING_TO_FUNCTION();

    value->MechanismType = (uint32_t)pMechanism->mechanism;
    value->MechanismParamMp = NULL;

    if (pMechanism->pParameter == NULL)
    {
        if (pMechanism->ulParameterLen != 0)
        {
            log_message(LOG_LEVEL_ERROR, "pMechanism->pParameter == NULL and pMechanism->ulParameterLen != 0. In function %s.", __FUNCTION__);
            return NMRPC_BAD_ARGUMENT;
        }

        return NMRPC_OK;
    }

    switch (pMechanism->mechanism)
    {
    case CKM_SHA512_T:
    case CKM_MD2_HMAC_GENERAL:
    case CKM_MD5_HMAC_GENERAL:
    case CKM_RIPEMD128_HMAC_GENERAL:
    case CKM_RIPEMD160_HMAC_GENERAL:
    case CKM_SHA_1_HMAC_GENERAL:
    case CKM_SHA224_HMAC_GENERAL:
    case CKM_SHA256_HMAC_GENERAL:
    case CKM_SHA384_HMAC_GENERAL:
    case CKM_SHA512_HMAC_GENERAL:
    case CKM_SHA512_224_HMAC_GENERAL:
    case CKM_SHA512_256_HMAC_GENERAL:
    case CKM_SHA3_224_HMAC_GENERAL:
    case CKM_SHA3_256_HMAC_GENERAL:
    case CKM_SHA3_384_HMAC_GENERAL:
    case CKM_SHA3_512_HMAC_GENERAL:
    case CKM_BLAKE2B_160_HMAC_GENERAL:
    case CKM_BLAKE2B_256_HMAC_GENERAL:
    case CKM_BLAKE2B_384_HMAC_GENERAL:
    case CKM_BLAKE2B_512_HMAC_GENERAL:
    case CKM_AES_CMAC_GENERAL:
    case CKM_CAMELLIA_MAC_GENERAL:
        return CreateMacGeneralParams(value, pMechanism);
        break;

    case CKM_RSA_PKCS_PSS:
    case CKM_SHA1_RSA_PKCS_PSS:
    case CKM_SHA224_RSA_PKCS_PSS:
    case CKM_SHA256_RSA_PKCS_PSS:
    case CKM_SHA384_RSA_PKCS_PSS:
    case CKM_SHA512_RSA_PKCS_PSS:
    case CKM_SHA3_224_RSA_PKCS_PSS:
    case CKM_SHA3_256_RSA_PKCS_PSS:
    case CKM_SHA3_384_RSA_PKCS_PSS:
    case CKM_SHA3_512_RSA_PKCS_PSS:
        return CreateRsaPkcsPssParams(value, pMechanism);
        break;

    case CKM_CONCATENATE_DATA_AND_BASE:
    case CKM_CONCATENATE_BASE_AND_DATA:
    case CKM_XOR_BASE_AND_DATA:
    case CKM_AES_ECB_ENCRYPT_DATA:
    case CKM_CAMELLIA_ECB_ENCRYPT_DATA:
        return CreateKeyDerivationStringData(value, pMechanism);
        break;

    case CKM_AES_CBC_ENCRYPT_DATA:
        return CreateAesCbcEncryptDataparams(value, pMechanism);
        break;

    case CKM_CAMELLIA_CBC_ENCRYPT_DATA:
        return CreateCamelliaCbcEncryptDataparams(value, pMechanism);
        break;

    case CKM_CONCATENATE_BASE_AND_KEY:
        return CreateConcatenateBaseAndKey(value, pMechanism);
        break;

    case CKM_EXTRACT_KEY_FROM_KEY:
        return CreateExtractKeyFromKey(value, pMechanism);
        break;

    case CKM_ECDH1_DERIVE:
    case CKM_ECDH1_COFACTOR_DERIVE:
        return CreateEcdh1DeriveParams(value, pMechanism);
        break;

    case CKM_AES_CBC:
    case CKM_AES_CBC_PAD:
    case CKM_AES_CFB1:
    case CKM_AES_CFB8:
    case CKM_AES_CFB64:
    case CKM_AES_CFB128:
    case CKM_AES_OFB:
    case CKM_AES_CTS:
    case CKM_AES_GMAC:
    case CKM_CAMELLIA_CBC:
    case CKM_CAMELLIA_CBC_PAD:
        return CreateRawParams(value, pMechanism);
        break;

    case CKM_AES_CTR:
        return CreateAesCtrParams(value, pMechanism);
        break;

    case  CKM_AES_GCM:
        return CreateGcmParams(value, pMechanism);
        break;

    case  CKM_AES_CCM:
        return CreateCcmParams(value, pMechanism);
        break;

    case  CKM_RSA_PKCS_OAEP:
        return CreateRsaPkcsOaepParams(value, pMechanism);
        break;

    case CKM_CHACHA20:
        return CreateChacha20Params(value, pMechanism);
        break;

    case CKM_SALSA20:
        return CreateSalsa20Params(value, pMechanism);
        break;

    case CKM_CHACHA20_POLY1305:
        return CreateSalsa20Poly1305Params(value, pMechanism);
        break;

    case CKM_EDDSA:
        return CreateEddsaParams(value, pMechanism);
        break;

    case CKM_ML_DSA:
    case CKM_HASH_ML_DSA_SHA224:
    case CKM_HASH_ML_DSA_SHA256:
    case CKM_HASH_ML_DSA_SHA384:
    case CKM_HASH_ML_DSA_SHA512:
    case CKM_HASH_ML_DSA_SHA3_224:
    case CKM_HASH_ML_DSA_SHA3_256:
    case CKM_HASH_ML_DSA_SHA3_384:
    case CKM_HASH_ML_DSA_SHA3_512:
    case CKM_HASH_ML_DSA_SHAKE128:
    case CKM_HASH_ML_DSA_SHAKE256:
    case CKM_SLH_DSA:
    case CKM_HASH_SLH_DSA_SHA224:
    case CKM_HASH_SLH_DSA_SHA256:
    case CKM_HASH_SLH_DSA_SHA384:
    case CKM_HASH_SLH_DSA_SHA512:
    case CKM_HASH_SLH_DSA_SHA3_224:
    case CKM_HASH_SLH_DSA_SHA3_256:
    case CKM_HASH_SLH_DSA_SHA3_384:
    case CKM_HASH_SLH_DSA_SHA3_512:
    case CKM_HASH_SLH_DSA_SHAKE128:
    case CKM_HASH_SLH_DSA_SHAKE256:
        return CreateSignAdditionalContextParams(value, pMechanism);
        break;

    case CKM_HASH_ML_DSA:
    case CKM_HASH_SLH_DSA:
        return CreateHashSignAdditionalContextParams(value, pMechanism);
        break;

    case CKM_HKDF_DERIVE:
        return CreateHkdfParams(value, pMechanism);
        break;

    case CKM_SP800_108_COUNTER_KDF:
    case CKM_SP800_108_DOUBLE_PIPELINE_KDF:
        return CreateCkSp800_108KdfParams(value, pMechanism);
        break;

    case CKM_SP800_108_FEEDBACK_KDF:
        return CreateCkSp800_108FeedbackKdfParams(value, pMechanism);
        break;

    case CKM_PKCS5_PBKD2:
        return CreateCkp_CkPkcs5Pbkd2Params2(value, pMechanism);
        break;

    default:
        break;
    }

    return NMRPC_OK;
}

void MechanismValue_Destroy(MechanismValue* value)
{
    LOG_TRACE_ENTERING_TO_FUNCTION();

    if (value == NULL)
    {
        log_message(LOG_LEVEL_TRACE, "Parameter value in MechanismValue_Destroy is NULL.");
        return;
    }

    if (value->MechanismParamMp != NULL)
    {
        Binary_Release(value->MechanismParamMp);
        free((void*)value->MechanismParamMp);
        value->MechanismParamMp = NULL;
    }
}

CK_RV SetAttributesToTemplate(GetAttributeOutValue* values, CK_ATTRIBUTE_PTR pTemplate, CK_ULONG ulCount, int recursionLevel)
{
    assert(values != NULL);
    assert(pTemplate != NULL);

    log_message(LOG_LEVEL_INFO, "Entering to function %s with recursionLevel %i", __FUNCTION__, recursionLevel);

    if (recursionLevel > BOUNCY_HSM_LIB_MAX_NESTED_CKARRAYS)
    {
        log_message(LOG_LEVEL_ERROR, "The nested C_ATTRIBUTE[] arrays have reached the maximum allowed nesting depth of %i in the %s function.", BOUNCY_HSM_LIB_MAX_NESTED_CKARRAYS, __FUNCTION__);
        return CKR_TEMPLATE_INCONSISTENT;
    }

    CK_ULONG i;
    CK_RV rvMethod = CKR_OK;

    for (i = 0; i < ulCount; i++)
    {
        GetAttributeOutValue* outAttrPtr = &values[i];
        CK_ULONG newValueLen = 0;

        if (!outAttrPtr->ValueLen.EffectivelyInfinite
            && !outAttrPtr->ValueLen.InformationSensitive
            && !outAttrPtr->ValueLen.UnavailableInformation)
        {
            if (outAttrPtr->ValueType == AttrValueToNative_TypeHint_Binary)
            {
                newValueLen = ConvertCkSpecialUint(outAttrPtr->ValueLen);
            }
            else if (outAttrPtr->ValueType == AttrValueToNative_TypeHint_Bool)
            {
                newValueLen = sizeof(CK_BBOOL);
            }
            else if (outAttrPtr->ValueType == AttrValueToNative_TypeHint_CkUlong)
            {
                newValueLen = sizeof(CK_ULONG);
            }
            else if (outAttrPtr->ValueType == AttrValueToNative_TypeHint_CkDate)
            {
                newValueLen = (outAttrPtr->ValueCkDate == NULL) ? 0 : sizeof(CK_DATE);
            }
            else if (outAttrPtr->ValueType == AttrValueToNative_TypeHint_UintArray)
            {
                newValueLen = (outAttrPtr->ValueUintArray == NULL) ? 0 : (outAttrPtr->ValueUintArray->Array.length * sizeof(CK_ULONG));
            }
            else if (outAttrPtr->ValueType == AttrValueToNative_TypeHint_CkAttributeArray)
            {
                newValueLen = outAttrPtr->ValueTemplate->AttributeTypes.length * sizeof(CK_ATTRIBUTE);
            }
            else
            {
                log_message(LOG_LEVEL_ERROR, "Invalid ValueType %i on line %i in function %s.", (int)outAttrPtr->ValueType, __LINE__, __FUNCTION__);
                return CKR_DEVICE_ERROR;
            }

            if (pTemplate[i].pValue != NULL)
            {
                if (newValueLen > pTemplate[i].ulValueLen)
                {
                    log_message(LOG_LEVEL_TRACE, "Invalid value length for attribute %i (expected len %i actual %i) on line %i in function %s", (int)pTemplate[i].type, (int)newValueLen, (int)pTemplate[i].ulValueLen, __LINE__, __FUNCTION__);
                    rvMethod = CKR_BUFFER_TOO_SMALL;
                    pTemplate[i].ulValueLen = newValueLen;
                    continue;
                }

                if (outAttrPtr->ValueType == AttrValueToNative_TypeHint_Binary)
                {
                    memcpy_s(pTemplate[i].pValue, (size_t)pTemplate[i].ulValueLen, outAttrPtr->ValueBytes.data, outAttrPtr->ValueBytes.size);
                }
                else if (outAttrPtr->ValueType == AttrValueToNative_TypeHint_Bool)
                {
                    *((CK_BBOOL*)pTemplate[i].pValue) = (CK_BBOOL)(outAttrPtr->ValueBool ? CK_TRUE : CK_FALSE);
                }
                else if (outAttrPtr->ValueType == AttrValueToNative_TypeHint_CkUlong)
                {
                    *((CK_ULONG*)pTemplate[i].pValue) = (CK_ULONG)outAttrPtr->ValueUint;
                }
                else if (outAttrPtr->ValueType == AttrValueToNative_TypeHint_CkDate)
                {
                    if (outAttrPtr->ValueCkDate != NULL)
                    {
                        CK_DATE* date = (CK_DATE*)pTemplate[i].pValue;

                        date->day[0] = (CK_CHAR)outAttrPtr->ValueCkDate[0];
                        date->day[1] = (CK_CHAR)outAttrPtr->ValueCkDate[1];
                        date->month[0] = (CK_CHAR)outAttrPtr->ValueCkDate[3];
                        date->month[1] = (CK_CHAR)outAttrPtr->ValueCkDate[4];
                        date->year[0] = (CK_CHAR)outAttrPtr->ValueCkDate[6];
                        date->year[1] = (CK_CHAR)outAttrPtr->ValueCkDate[7];
                        date->year[2] = (CK_CHAR)outAttrPtr->ValueCkDate[8];
                        date->year[3] = (CK_CHAR)outAttrPtr->ValueCkDate[9];
                    }
                }
                else if (outAttrPtr->ValueType == AttrValueToNative_TypeHint_UintArray)
                {
                    CK_ULONG* destinationUintArray = (CK_ULONG*)pTemplate[i].pValue;
                    size_t j;
                    size_t arrayLength = (size_t)outAttrPtr->ValueUintArray->Array.length;
                    uint32_t* uintArray = outAttrPtr->ValueUintArray->Array.array;
                    for (j = 0; j < arrayLength; j++)
                    {
                        destinationUintArray[j] = (CK_ULONG)uintArray[j];
                    }
                }
                else if (outAttrPtr->ValueType == AttrValueToNative_TypeHint_CkAttributeArray)
                {
                    if (outAttrPtr->ValueTemplate->AttributeTypes.length != outAttrPtr->ValueTemplate->Values.length)
                    {
                        log_message(LOG_LEVEL_ERROR, "Invalid server response for CkAttributeArray: outAttrPtr->ValueTemplate->AttributeTypes.length != outAttrPtr->ValueTemplate->Values.length");
                        return CKR_DEVICE_ERROR;
                    }

                    CK_ATTRIBUTE* destinationTemplate = (CK_ATTRIBUTE*)pTemplate[i].pValue;

                    CK_ULONG itemCount = (CK_ULONG)outAttrPtr->ValueTemplate->Values.length;
                    CK_ULONG index;
                    for (index = 0; index < itemCount; index++)
                    {
                        destinationTemplate[index].type = (CK_ATTRIBUTE_TYPE)(outAttrPtr->ValueTemplate->AttributeTypes.array[index]);
                    }

                    CK_RV rvData = SetAttributesToTemplate(outAttrPtr->ValueTemplate->Values.array,
                        destinationTemplate,
                        itemCount,
                        recursionLevel + 1);
                    if (rvData != CKR_OK)
                    {
                        log_message(LOG_LEVEL_ERROR, "Nested function %s in recursion level %i returns error code %i (CKR).", __FUNCTION__, recursionLevel + 1, (int)rvData);
                        rvMethod = rvData;
                    }
                }
                else if (outAttrPtr->ValueType == AttrValueToNative_TypeHint_Void)
                {
                    log_message(LOG_LEVEL_TRACE, "Void ValueType, skip processing, on line %i in function %s.", __LINE__, __FUNCTION__);
                }
                else
                {
                    log_message(LOG_LEVEL_ERROR, "Invalid ValueType %i on line %i in function %s.", (int)outAttrPtr->ValueType, __LINE__, __FUNCTION__);
                    return CKR_DEVICE_ERROR;
                }
            }
        }
        else
        {
            newValueLen = ConvertCkSpecialUint(outAttrPtr->ValueLen);
        }

        pTemplate[i].ulValueLen = newValueLen;
    }

    return rvMethod;
}