#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <time.h>
#include <ctype.h>
#include "globalContext.h"
#include "platformHelper.h"
#include "logger.h"
#include <assert.h>

#ifndef _WIN32
#define FMT_HEADER_ONLY
//#include <fmt/format.h>
#endif // !_WIN32

#ifdef _WIN32
#include "includeWindows.h"
#else
#include <sys/types.h>
#include <sys/syscall.h> 
#include <unistd.h>
#endif // __WIN32

static void myRandAddSeed(unsigned long* generator, unsigned long additionalSeed)
{
    assert(generator != NULL);

    unsigned long next = *generator;
    next = next ^ additionalSeed;
    next = next * 1103515245 + 12345;

    *generator = next;
}

static unsigned int myRandNext(unsigned long* generator)
{
    assert(generator != NULL);

    unsigned long next = *generator;
    next = next * 1103515245 + 12345;
    *generator = next;

    return((unsigned int)(next / 65536) % 32768);
}

static void myRandChars(unsigned long* generator, char* buffer, size_t len)
{
    assert(generator != NULL);
    assert(buffer != NULL);

    size_t i;
    const char chars[] = "qwertzuiopasdfghjklyxcvbnm0123456789_";

    for (i = 0; i < len; i++)
    {
        unsigned int index = myRandNext(generator);
        buffer[i] = chars[index % (sizeof(chars) - 1)];
    }

    buffer[len] = 0;
}

static void trimEnd(char* str)
{
    if (str == NULL) return;

    size_t len = strlen(str);

    while (len > 0 && isspace((unsigned char)str[len - 1]))
    {
        str[--len] = '\0';
    }
}

#ifdef _WIN32
static char* toUtf8(const wchar_t* src, int* out_len)
{
    assert(src != NULL);

    size_t src_length = wcslen(src);
    int length = WideCharToMultiByte(CP_UTF8, 0, src, (int)src_length, 0, 0, NULL, NULL);
    if (length == 0)
    {
        return NULL;
    }

    char* output_buffer = (char*)malloc(sizeof(char) * (length + 1));
    if (output_buffer == NULL)
    {
        return NULL;
    }

    WideCharToMultiByte(CP_UTF8, 0, src, (int)src_length, output_buffer, length, NULL, NULL);
    output_buffer[length] = 0;

    if (out_len != NULL)
    {
        *out_len = length;
    }

    return output_buffer;
}

static bool GetCurrentProgramName(char* buffer, size_t maxSize)
{
    assert(buffer != NULL);

    wchar_t szFileName[MAX_PATH];
    int len;

    if (GetModuleFileName(NULL, szFileName, MAX_PATH) == 0)
    {
        return false;
    }

    wchar_t* last = wcsrchr(szFileName, L'\\');
    if (last != NULL)
    {
        last++;
    }
    else
    {
        last = szFileName;
    }

    char* utfName = toUtf8(last, &len);
    if (utfName == NULL)
    {
        return false;
    }

    if (((size_t)len) >= maxSize)
    {
        utfName[maxSize - 1] = 0;
    }

    strcpy_s(buffer, maxSize, utfName);
    free((void*)utfName);

    return true;
}
#else
static bool GetCurrentProgramName(char* buffer, size_t maxSize)
{
    assert(buffer != NULL);

    FILE* procFile = fopen("/proc/self/comm", "r");
    if (procFile == NULL)
    {
        log_message(LOG_LEVEL_ERROR, "Can not open /proc/self/comm.");
        return false;
    }
    size_t readChars = fread(buffer, sizeof(char), maxSize - 1, procFile);
    if (readChars < maxSize)
    {
        buffer[readChars] = 0;
    }
    else
    {
        buffer[maxSize - 1] = 0;
    }

    trimEnd(buffer);

    int rv = fclose(procFile);
    if (rv != 0)
    {
        log_message(LOG_LEVEL_ERROR, "Can not close /proc/self/comm.");
        return false;
    }

    return (readChars > 0);
}
#endif

static bool envVariableDup(const char* name, char** variableValuePtr)
{
    assert(name != NULL);

    if (variableValuePtr == NULL)
    {
        return false;
    }

#ifdef _WIN32
    DWORD rv = GetEnvironmentVariableA(name, NULL, 0);
    if (rv == 0)
    {
        if (GetLastError() == ERROR_ENVVAR_NOT_FOUND)
        {
            *variableValuePtr = NULL;
            return true;
        }
        else
        {
            return false;
        }
    }

    char* buffer = (char*)malloc((size_t)rv);
    if (buffer == NULL)
    {
        return false;
    }

    rv = GetEnvironmentVariableA(name, buffer, rv);
    if (rv == 0)
    {
        free((void*)buffer);
        if (GetLastError() == ERROR_ENVVAR_NOT_FOUND)
        {
            *variableValuePtr = NULL;
            return true;
        }
        else
        {
            return false;
        }
    }

    *variableValuePtr = buffer;
    return true;
#else
    char* variable = getenv(name);
    if (variable == NULL)
    {
        *variableValuePtr = NULL;
        return true;
    }
    else
    {
        char* buffer = (char*)malloc(strlen(variable) + 1);
        if (buffer == NULL)
        {
            return false;
        }

        if (strcpy_s(buffer, strlen(variable) + 1, variable) != 0)
        {
            free((void*)buffer);
            return false;
        }

        *variableValuePtr = buffer;
        return true;
    }
#endif
}

// "Server=127.0.0.1; Port=8765; LogTarget=ErrorConsole; LogLevel=Error; Tag=45695;"
static bool parseConnectionString(const char* connectionString, const char* name, char* outValue, int* sizePtr)
{
    if (connectionString == NULL || name == NULL || sizePtr == NULL)
    {
        return false;
    }

    bool rv = false;

    size_t nameLen = strlen(name);

    char* newName = (char*)malloc(nameLen + 2);
    if (newName == NULL)
    {
        return false;
    }

    strcpy_s(newName, nameLen + 2, name);
    newName[nameLen] = '=';
    newName[nameLen + 1] = 0;

    const char* startValue = strstr(connectionString, newName);
    if (startValue == NULL)
    {
        *sizePtr = 0;
        rv = true;
    }
    else
    {
        int size = 0;
        startValue += nameLen + 1;
        while (startValue[size] != ';' && startValue[size] != 0)
        {
            size++;
        }

        if (outValue == NULL)
        {
            *sizePtr = size + 1;
            rv = true;
        }
        else
        {
            if (*sizePtr < size + 1)
            {
                rv = false;
            }
            else
            {
                strncpy_s(outValue, *sizePtr, startValue, size);
                outValue[size] = 0; // Fix strncpy
                *sizePtr = size + 1;
                rv = true;
            }
        }
    }

    free(newName);
    return rv;
}

static bool parseConnectionStringOrDefault(const char* connectionString, const char* name, char* outValue, size_t outValueSize, const char* defaultValue)
{
    assert(connectionString != NULL);
    assert(name != NULL);
    assert(outValue != NULL);

    int size = (int)outValueSize;

    if (!parseConnectionString(connectionString, name, outValue, &size))
    {
        return false;
    }

    if (size == 0)
    {
        if (strcpy_s(outValue, outValueSize, defaultValue) != 0)
        {
            return false;
        }
    }

    return true;
}

static void configureLogging(const char* configurationString)
{
    assert(configurationString != NULL);

    char targetBuffer[64];
    char levelBuffer[64];

    if (!parseConnectionStringOrDefault(configurationString, "LogTarget", targetBuffer, sizeof(targetBuffer), LOG_TARGET_ERR_CONSOLE))
    {
        log_message(LOG_LEVEL_ERROR, "Error during reading LogTarget.");
        return;
    }

    if (!parseConnectionStringOrDefault(configurationString, "LogLevel", levelBuffer, sizeof(levelBuffer), LOG_LEVEL_ERROR_NAME))
    {
        log_message(LOG_LEVEL_ERROR, "Error during reading LogLevel.");
        return;
    }

    if (!logger_init(levelBuffer, targetBuffer))
    {
        log_message(LOG_LEVEL_ERROR, "Error during logger initialization. Check LogTarget and LogLevel setting.");
    }
}

GlobalContext_t globalContext;

void GlobalContextInit(void)
{
#ifdef _WIN32
    uint64_t pid = (uint64_t)GetCurrentProcessId();
    uint64_t threadId = (uint64_t)GetCurrentThreadId();
#else
    uint64_t pid = (uint64_t)getpid();
    uint64_t threadId = (uint64_t)syscall(SYS_gettid);
#endif

    unsigned long generator = (unsigned long)time(NULL);
    myRandAddSeed(&generator, (unsigned long)pid);
    myRandAddSeed(&generator, (unsigned long)threadId);

    myRandChars(&generator, globalContext.appIdRandomChars, 24);

    if (!GetCurrentProgramName(globalContext.appIdName, sizeof(globalContext.appIdName)))
    {
        strcpy_s(globalContext.appIdName, sizeof(globalContext.appIdName), "unknown");
    }

    globalContext.appId.Pid = pid;
    globalContext.appId.AppName = globalContext.appIdName;
    globalContext.appId.AppNonce = globalContext.appIdRandomChars;

    strcpy_s(globalContext.server, sizeof(globalContext.server), BOUNCY_HSM_DEFAULT_SERVER);
    strcpy_s(globalContext.tag, sizeof(globalContext.tag), "");
    globalContext.port = BOUNCY_HSM_DEFAULT_PORT;

    logger_init(LOG_LEVEL_ERROR_NAME, LOG_TARGET_ERR_CONSOLE);

    char* cfgString = NULL;
    if (!envVariableDup(BOUNCY_HSM_CFG_STRING, &cfgString))
    {
        log_message(LOG_LEVEL_ERROR, "Error during read environment variable.");
        return;
    }

    if (cfgString != NULL)
    {
        if (!parseConnectionStringOrDefault(cfgString, "Server", globalContext.server, sizeof(globalContext.server), BOUNCY_HSM_DEFAULT_SERVER))
        {
            log_message(LOG_LEVEL_ERROR, "Error during reading Server.");
            free((void*)cfgString);
            return;
        }

        char portBuffer[12];
        int portBufferSize = (int)sizeof(portBuffer);
        if (!parseConnectionString(cfgString, "Port", portBuffer, &portBufferSize))
        {
            log_message(LOG_LEVEL_ERROR, "Error during reading Port.");
            free((void*)cfgString);
            return;
        }

        if (portBufferSize != 0)
        {
            int portValue;
#ifdef _WIN32
            int rv = sscanf_s(portBuffer, "%d", &portValue);
#else
            int rv = sscanf(portBuffer, "%d", &portValue);
#endif
            if (rv != 1)
            {
                log_message(LOG_LEVEL_ERROR, "Error during reading Port. Is not number.");
                free((void*)cfgString);
                return;
            }

            if (portValue < 0 || portValue > 65535)
            {
                log_message(LOG_LEVEL_ERROR, "Error during reading Port. Invalid port number: %d.", portValue);
                free((void*)cfgString);
                return;
            }

            globalContext.port = portValue;
        }

        if (!parseConnectionStringOrDefault(cfgString, "Tag", globalContext.tag, sizeof(globalContext.tag), ""))
        {
            log_message(LOG_LEVEL_ERROR, "Error during reading Tag.");
            free((void*)cfgString);
            return;
        }

        configureLogging(cfgString);
        free((void*)cfgString);
    }

    log_message(LOG_LEVEL_INFO, "PKCS#11 library successfully initialized.");
    log_message(LOG_LEVEL_INFO, "Config - pid %lu AppName: %s Nonce: %s", (unsigned long)globalContext.appId.Pid, globalContext.appId.AppName, globalContext.appId.AppNonce);
    log_message(LOG_LEVEL_INFO, "Config - Server: %s Port: %i", globalContext.server, globalContext.port);
    log_message(LOG_LEVEL_INFO, "Config - Tag: %s", globalContext.tag);
}

