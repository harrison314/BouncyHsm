using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using BouncyHsm.Client;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Text;

namespace Aspire.Hosting;

public static class BouncyHsmBuilderExtensions
{
    private const string HttpClientName = "BouncyHsmResourceClient";

    [AspireExport]
    public static IResourceBuilder<BouncyHsmResource> AddBouncyHsm(this IDistributedApplicationBuilder builder, [ResourceName] string name, BouncyHsmImage? image = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrEmpty(name);

        if (image == null)
        {
            image = BouncyHsmImage.Current;
        }

        builder.Services.AddHttpClient(HttpClientName, client =>
        {
        });

        BouncyHsmResource bouncyHsmResource = new BouncyHsmResource(name);
        IResourceBuilder<BouncyHsmResource> rsBuilder = builder.AddResource(bouncyHsmResource)
             .WithImage(image.Image, image.Tag)
             .WithImagePullPolicy(ImagePullPolicy.Default)
                 .WithHttpEndpoint(targetPort: 8080, name: EndpointName.Http)
                 .WithEndpoint(EndpointName.Tcp, e =>
                 {
                     e.TargetPort = 8765;
                     e.Protocol = System.Net.Sockets.ProtocolType.Tcp;
                 })
                 .WithHttpHealthCheck("/health", endpointName: EndpointName.Http)
                 .OnResourceReady(async (resource, readyEvent, ct) =>
                 {
                     if (resource.InitializeTasks.Any())
                     {
                         EndpointReference apiEndpoint = resource.GetEndpoint(EndpointName.Http);
                         IHttpClientFactory httpClientFactory = readyEvent.Services.GetRequiredService<IHttpClientFactory>();
                         ILogger<BouncyHsm.Aspire.Hosting.BouncyHsm> logger = readyEvent.Services.GetRequiredService<ILogger<BouncyHsm.Aspire.Hosting.BouncyHsm>>();
                         HttpClient httpClient = httpClientFactory.CreateClient(HttpClientName);

                         BouncyHsmClient client = new BouncyHsmClient(apiEndpoint.Url, httpClient);

                         foreach (BouncyHsmInitializeTask task in resource.InitializeTasks)
                         {
                             await task.Invoke(client, logger, ct);
                         }
                     }
                 });


        return rsBuilder;
    }

    [AspireExport]
    public static IResourceBuilder<BouncyHsmResource> WithStorage(this IResourceBuilder<BouncyHsmResource> builder, BouncyHsmStorage storage, string? mapVolumePath = null)
    {
        ArgumentNullException.ThrowIfNull(builder);

        string storageValue = storage switch
        {
            BouncyHsmStorage.InMemory => "InMemory",
            BouncyHsmStorage.LiteDbInVolume => "LiteDb",
            _ => throw new NotImplementedException($"Enum value {storage} is not supported.")
        };

        builder = builder.WithEnvironment("BouncyHsm_PersistenceStorageType", storageValue);

        if (!string.IsNullOrEmpty(mapVolumePath))
        {
            builder = builder.WithBindMount(mapVolumePath, "/var/BouncyHsm/");
        }

        return builder;
    }

    [AspireExport]
    public static IResourceBuilder<BouncyHsmResource> WithDatabaseFile(this IResourceBuilder<BouncyHsmResource> builder, string databaseFilePath)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder = builder.WithEnvironment("BouncyHsm_PersistenceStorageType", "LiteDb");

        builder.WithContainerFiles("/var/BouncyHsm/BouncyHsm.db",
            databaseFilePath,
            1654,
            1654,
            UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.UserRead | UnixFileMode.UserWrite);

        return builder;
    }

    [AspireExport]
    public static IResourceBuilder<BouncyHsmResource> WithProfile(this IResourceBuilder<BouncyHsmResource> builder, string profileFilePath)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder = builder.WithEnvironment("BouncyHsm_BouncyHsmSetup__ProfileFilePath", "/var/BouncyHsm/Profile.json");

        builder.WithContainerFiles("/var/BouncyHsm/Profile.json",
            profileFilePath,
            1654,
            1654,
            UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.UserRead | UnixFileMode.UserWrite);

        return builder;
    }
}
