using System;

namespace BouncyHsm.Core.Services.Utils;

internal sealed class AsyncReaderWriterLock : IDisposable
{
    private readonly SemaphoreSlim turnstile = new SemaphoreSlim(1, 1);
    private readonly SemaphoreSlim roomEmpty = new SemaphoreSlim(1, 1);
    private readonly SemaphoreSlim readerMutex = new SemaphoreSlim(1, 1);
    private readonly AsyncLocal<OwnershipToken?> ownership = new AsyncLocal<OwnershipToken?>();
    private int readers;

    public ValueTask<IDisposable> EnterReadAsync(CancellationToken cancellationToken = default)
    {
        OwnershipToken owner = this.StartAcquisition();
        return this.EnterReadCoreAsync(cancellationToken, owner);
    }

    public ValueTask<IDisposable> EnterWriteAsync(CancellationToken cancellationToken = default)
    {
        OwnershipToken owner = this.StartAcquisition();
        return this.EnterWriteCoreAsync(cancellationToken, owner);
    }

    private OwnershipToken StartAcquisition()
    {
        if (this.ownership.Value?.IsActive == true)
        {
            throw new InvalidOperationException("This lock cannot be acquired recursively.");
        }

        OwnershipToken owner = new();
        this.ownership.Value = owner;
        return owner;
    }

    private async ValueTask<IDisposable> EnterReadCoreAsync(CancellationToken cancellationToken, OwnershipToken owner)
    {
        try
        {
            await this.turnstile.WaitAsync(cancellationToken).ConfigureAwait(false);
            this.turnstile.Release();

            await this.readerMutex.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                if (this.readers == 0)
                {
                    await this.roomEmpty.WaitAsync(cancellationToken).ConfigureAwait(false);
                }

                this.readers++;
            }
            catch
            {
                this.readerMutex.Release();
                throw;
            }

            this.readerMutex.Release();
            return new Releaser(this, isWriter: false, owner);
        }
        catch
        {
            owner.Deactivate();
            throw;
        }
    }

    private async ValueTask<IDisposable> EnterWriteCoreAsync(CancellationToken cancellationToken, OwnershipToken owner)
    {
        try
        {
            await this.turnstile.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                await this.roomEmpty.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                this.turnstile.Release();
                throw;
            }

            return new Releaser(this, isWriter: true, owner);
        }
        catch
        {
            owner.Deactivate();
            throw;
        }
    }

    public void Dispose()
    {
        this.turnstile.Dispose();
        this.roomEmpty.Dispose();
        this.readerMutex.Dispose();
    }

    private void ExitRead()
    {
        this.readerMutex.Wait();
        try
        {
            this.readers--;
            if (this.readers == 0)
            {
                this.roomEmpty.Release();
            }
        }
        finally
        {
            this.readerMutex.Release();
        }
    }

    private void ExitWrite()
    {
        this.roomEmpty.Release();
        this.turnstile.Release();
    }

    private sealed class Releaser : IDisposable
    {
        private readonly AsyncReaderWriterLock asyncLock;
        private readonly bool isWriter;
        private readonly OwnershipToken owner;

        public Releaser(AsyncReaderWriterLock asyncLock, bool isWriter, OwnershipToken owner)
        {
            this.asyncLock = asyncLock;
            this.isWriter = isWriter;
            this.owner = owner;
        }

        public void Dispose()
        {
            try
            {
                if (this.isWriter)
                {
                    this.asyncLock.ExitWrite();
                }
                else
                {
                    this.asyncLock.ExitRead();
                }
            }
            finally
            {
                this.owner.Deactivate();
            }
        }
    }

    private sealed class OwnershipToken
    {
        private int isActive;

        public bool IsActive
        {
            get => Volatile.Read(ref this.isActive) != 0;
        }

        public OwnershipToken()
        {
            this.isActive = 1;
        }
        public void Deactivate()
        {
            Interlocked.Exchange(ref this.isActive, 0);
        }
    }
}
