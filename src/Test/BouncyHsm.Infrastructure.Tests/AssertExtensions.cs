using BouncyHsm.Core.UseCases.Contracts;

namespace BouncyHsm.Infrastructure.Tests;

internal static class AssertExtensions
{
    public static T AssertOkValue<T>(this DomainResult<T> result)
    {
        Assert.IsNotNull(result);
        if (result is DomainResult<T>.Ok ok)
        {
            return ok.Value;
        }

        Assert.Fail($"Result {result} is not OK domain result.");
        return default;
    }
}
