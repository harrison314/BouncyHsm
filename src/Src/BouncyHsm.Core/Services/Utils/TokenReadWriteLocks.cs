using BouncyHsm.Core.Services.Contracts.Entities;
using System;
using System.Collections.Generic;
using System.Text;

namespace BouncyHsm.Core.Services.Utils;

internal static class TokenReadWriteLocks
{
    private static readonly AsyncReaderWriterLock asyncReaderWriterLock = new AsyncReaderWriterLock();
    public static async ValueTask<IDisposable?> AcquireRead(uint slotId, CancellationToken cancellationToken)
    {
        return await asyncReaderWriterLock.EnterReadAsync(cancellationToken);
    }

    public static async ValueTask<IDisposable?> AcquireWrite(uint slotId, CancellationToken cancellationToken)
    {
        return await asyncReaderWriterLock.EnterWriteAsync(cancellationToken);
    }
}
