#include "platformHelper.h"
#include <stdint.h>
#include <string.h>
#include <stdio.h>
#include <stdlib.h>
#include <stdarg.h>
#include <time.h>
#include <assert.h>

#if defined(__linux__) || (defined(__APPLE__) && defined(__MACH__))
#include <sys/types.h>
#include <unistd.h>
#include <errno.h> 

#define _GCC_EINVAL 22
#define _GCC_ERANGE 34

int strcpy_s(char* destination, size_t SizeInBytes, const char* _Source)
{
    if (destination == NULL) return _GCC_EINVAL;
    if (SizeInBytes == 0) return _GCC_ERANGE;
    if (_Source == NULL)
    {
        destination[0] = 0;
        return _GCC_EINVAL;
    }

    size_t srcLen = strlen(_Source);
    if (srcLen >= SizeInBytes)
    {
        destination[0] = 0;
        return _GCC_ERANGE;
    }

    strcpy(destination, _Source);
    return 0;
}

int strncpy_s(char* destination, size_t destsz, const char* _Source, size_t count)
{
    if (destination == NULL) return _GCC_EINVAL;
    if (destsz == 0) return _GCC_ERANGE;
    if (_Source == NULL)
    {
        destination[0] = 0;
        return _GCC_EINVAL;
    }

    size_t srcSize = strlen(_Source);
    if (srcSize > count)
    {
        srcSize = count;
    }

    if (srcSize >= destsz)
    {
        destination[0] = 0;
        return _GCC_ERANGE;
    }

#pragma GCC diagnostic push
#pragma GCC diagnostic ignored "-Wstringop-overflow"
#pragma GCC diagnostic ignored "-Wstringop-truncation"
    strncpy(destination, _Source, srcSize);
#pragma GCC diagnostic pop

    return 0;
}

int memcpy_s(void* restrictDest, size_t destsz, const void* restrictSrc, size_t count)
{
    if (restrictDest == NULL || restrictSrc == NULL) return _GCC_EINVAL;
    if (count > destsz) return _GCC_EINVAL;

    memcpy(restrictDest, restrictSrc, count);
    return 0;
}

int sprintf_s(char* buffer, size_t sizeOfBuffer, const char* format, ...)
{
    assert(format != NULL);

    va_list ap;
    va_start(ap, format);
    int result = vsnprintf(buffer, sizeOfBuffer, format, ap);
    va_end(ap);
    return result;
}

#undef _GCC_EINVAL
#undef _GCC_ERANGE

bool GetCurrentComputerName(char* buffer, size_t maxSize)
{
    assert(buffer != NULL);

    int result = gethostname(buffer, maxSize);
    buffer[maxSize - 1] = 0;
    return result == 0;
}

#endif

#ifdef _WIN32

#include "includeWindows.h"

bool GetCurrentComputerName(char* buffer, size_t maxSize)
{
    assert(buffer != NULL);

    DWORD size = (DWORD)maxSize;
    return (bool)GetComputerNameA(buffer, &size);
}
#endif


#define MACRO_EXPLODE_STR(s) X_MACRO_EXPLODE_STR(s)
#define X_MACRO_EXPLODE_STR(s) #s

const char* GetPlatformName()
{
#if defined(BUILD_ENV)
    return MACRO_EXPLODE_STR(BUILD_ENV);
#elif  defined(_WIN32) || defined(__CYGWIN__)
    return  "Windows";
#elif defined(__linux__)
    return  "Linux";
#elif defined(__APPLE__) && defined(__MACH__)
    return  "MacOS";
#elif defined(__FreeBSD__)
    return "FreeBSD";
#elif defined(unix) || defined(__unix__) || defined(__unix)
    return  "Unix";
#else
    return  "Unknown";
#endif
}

#ifdef _WIN32

static char* LPWSTRtoUtf8(const LPWSTR src, int* out_len)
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

bool getProgramArgs(const char*** args, int* argc)
{
    if (args == NULL || argc == NULL)
    {
        return false;
    }

    LPWSTR* szArgList = NULL;
    int argCount;

    szArgList = CommandLineToArgvW((LPCWSTR)GetCommandLineW(), &argCount);
    if (szArgList == NULL)
    {
        // Unable to parse command line
        return false;
    }

    const char** arguments = (const char**)malloc(argCount * sizeof(char*));
    if (arguments == NULL)
    {
        LocalFree(szArgList);
        return false;
    }

    for (int i = 0; i < argCount; i++)
    {
        const char* utf8Chars = LPWSTRtoUtf8(szArgList[i], NULL);
        if (utf8Chars == NULL)
        {
            for (int j = 0; j < i; j++)
            {
                free((void*)arguments[j]);
            }

            free(arguments);
            LocalFree(szArgList);
            return false;
        }

        arguments[i] = utf8Chars;
    }

    if (szArgList != NULL)
    {
        LocalFree(szArgList);
    }

    *args = arguments;
    *argc = argCount;
    return true;
}

bool freeProgramArgs(const char*** args, int* argc)
{
    if (args == NULL || argc == NULL)
    {
        return false;
    }

    if (*args == NULL)
    {
        return true;
    }

    int i;
    int count = *argc;
    for (i = 0; i < count; i++)
    {
        const char* ptr = (*args)[i];
        if (ptr != NULL)
        {
            free((void*)ptr);
        }
    }

    free((void*)*args);
    *args = NULL;
    *argc = 0;
    return true;
}

#endif

#if defined(__linux__) || (defined(__APPLE__) && defined(__MACH__))

bool getProgramArgs(const char*** args, int* argc)
{
    if (args == NULL || argc == NULL)
    {
        return false;
    }

    FILE* fd = fopen("/proc/self/cmdline", "rb");
    if (fd == NULL)
    {
        return false;
    }

    char* buffer = NULL;
    size_t dataSize = 0;
    char tmpBuffer[4096];
    size_t bytesRead;

    while ((bytesRead = fread(tmpBuffer, 1, sizeof(tmpBuffer), fd)) > 0)
    {
        char* newBuffer = (char*)realloc(buffer, dataSize + bytesRead + 1);
        if (newBuffer == NULL)
        {
            if (buffer != NULL)
            {
                free((void*)buffer);
            }

            fclose(fd);
            return false;
        }

        buffer = newBuffer;
        memcpy(buffer + dataSize, tmpBuffer, bytesRead);
        dataSize += bytesRead;
        buffer[dataSize] = '\0';
    }

    fclose(fd);

    int arraySize = 0;
    size_t i = 0;
    for (i = 0; i < dataSize; i++)
    {
        if (buffer[i] == '\0')
        {
            arraySize++;
        }
    }

    const char** localArgs = (const char**)malloc(arraySize * sizeof(char*));
    if (localArgs == NULL)
    {
        if (buffer != NULL)
        {
            free((void*)buffer);
        }

        return false;
    }

    i = 0;
    int j = 0;

    while (i < dataSize)
    {
        char* dumpArgument = strdup(&buffer[i]);
        if (dumpArgument == NULL)
        {
            if (buffer != NULL)
            {
                free((void*)buffer);
            }

            if (localArgs != NULL)
            {
                int k;
                for (k = 0; k < j; k++)
                {
                    if (localArgs[k] != NULL)
                    {
                        free((void*)localArgs[k]);
                    }
                }
                free((void*)localArgs);
            }

            return false;
        }

        localArgs[j] = dumpArgument;
        j++;
        i += strlen(&buffer[i]) + 1;
    }

    free((void*)buffer);

    *args = localArgs;
    *argc = arraySize;
    return true;
}

bool freeProgramArgs(const char*** args, int* argc)
{
    if (args == NULL || argc == NULL)
    {
        return false;
    }

    if (*args == NULL)
    {
        return true;
    }

    int i;
    int count = *argc;
    for (i = 0; i < count; i++)
    {
        const char* ptr = (*args)[i];
        if (ptr != NULL)
        {
            free((void*)ptr);
        }
    }

    free((void*)*args);
    *args = NULL;
    *argc = 0;
    return true;
}

#endif

#if defined(__MINGW32__)
int vasprintf(char** strp, const char* fmt, va_list ap)
{
    va_list args;
    va_copy(args, ap);
    int len = vsnprintf(NULL, 0, fmt, args);
    va_end(args);
    if (len < 0)
    {
        return -1;
    }

    char* str = (char*)malloc((size_t)len + 1);
    if (str == NULL)
    {
        return -1;
    }

    va_copy(args, ap);
    int written = vsnprintf(str, (size_t)len + 1, fmt, args);
    va_end(args);
    if (written < 0)
    {
        free(str);
        return -1;
    }

    *strp = str;
    return written;
}
#endif

#if defined(__linux__) || (defined(__APPLE__) && defined(__MACH__))

void PlatformSleep(int milliseconds)
{
    assert(milliseconds >= 0);

#if _POSIX_C_SOURCE >= 199309L
    struct timespec ts;
    ts.tv_sec = milliseconds / 1000;
    ts.tv_nsec = (long)(milliseconds % 1000) * 1000000L;
    while (nanosleep(&ts, &ts) == -1 && errno == EINTR)
    {
    }
#else
    usleep(milliseconds * 1000);
#endif
}

#else

void PlatformSleep(int milliseconds)
{
    assert(milliseconds >= 0);

    Sleep((DWORD)milliseconds);
}

#endif