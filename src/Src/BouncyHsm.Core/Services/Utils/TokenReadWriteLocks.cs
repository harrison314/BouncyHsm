using System;
using System.Collections.Generic;
using System.Text;

namespace BouncyHsm.Core.Services.Utils;

internal static class TokenReadWriteLocks
{
    //TODO: If performance issues arise, create a separate lock for each slot. Like as ObjectWriteLocks.

    private static readonly AsyncReaderWriterLock globalLock = new AsyncReaderWriterLock();

    public static async ValueTask<IDisposable?> AcquireRead(uint slotId, CancellationToken cancellationToken)
    {
        System.Diagnostics.Debug.Assert(slotId != 0);

        return await globalLock.EnterReadAsync(cancellationToken);
    }

    public static async ValueTask<IDisposable?> AcquireWrite(uint slotId, CancellationToken cancellationToken)
    {
        System.Diagnostics.Debug.Assert(slotId != 0);

        return await globalLock.EnterWriteAsync(cancellationToken);
    }
}
