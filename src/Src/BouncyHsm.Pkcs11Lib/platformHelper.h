#ifndef PLATFORM_HELPER_H
#define PLATFORM_HELPER_H

#include <stdint.h>
#include <stdbool.h>
#include <stdarg.h>

#ifdef _WIN32
#include "includeWindows.h"


#define NEW_LINE_STR "\r\n"
#define GetCurrentPid() ((uint64_t)GetCurrentProcessId())
#define _InsertBreakpoint() DebugBreak()

#endif

#if defined(__linux__) || (defined(__APPLE__) && defined(__MACH__))
#include <sys/types.h>
#include <unistd.h>


#define NEW_LINE_STR "\n"
#define GetCurrentPid() ((uint64_t)getpid())
#define _InsertBreakpoint() __asm__("int3")

int strcpy_s(char* destination, size_t SizeInBytes, const char* _Source);
int strncpy_s(char* destination, size_t destsz, const char* _Source, size_t count);
int memcpy_s(void* restrictDest, size_t destsz, const void* restrictSrc, size_t count);
int sprintf_s(char* buffer, size_t sizeOfBuffer, const char* format, ...);

#endif

#if defined(__MINGW32__)
int vasprintf(char** strp, const char* fmt, va_list ap);
#endif

bool GetCurrentComputerName(char* buffer, size_t maxSize);
const char* GetPlatformName();
void PlatformSleep(int milliseconds);
bool getProgramArgs(const char*** args, int* argc);
bool freeProgramArgs(const char*** args, int* argc);

#define LIMIT_CSHARP_INT32_MAX 2147483647
#define LIMIT_CSHARP_UINT32_MAX 4294967295

#endif //PLATFORM_HELPER_H