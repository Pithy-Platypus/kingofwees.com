using Microsoft.Extensions.Configuration;

var builder = DistributedApplication.CreateBuilder(args);

// Tests pass PersistData=false so they never share the dev data volumes.
var persistData = builder.Configuration.GetValue("PersistData", true);

// Pinned: Aspire 17 defaults to mongo:9.0, and the dev data volume was written by 8.3.
var mongo = builder.AddMongoDB("mongo").WithImageTag("8.3");
if (persistData)
{
    mongo.WithDataVolume();
}
var kingDb = mongo.AddDatabase("king");

// Photos live in Blob storage: Azurite locally, the kingofweesphotos account in Azure (infra/README.md).
var storage = builder.AddAzureStorage("storage").RunAsEmulator(azurite =>
{
    if (persistData)
    {
        azurite.WithDataVolume();
    }
});
var photos = storage.AddBlobContainer("photos");

var server = builder.AddDotnetProject("server", "../KingOfWees.Server/KingOfWees.Server.csproj")
    .WithReference(kingDb)
    .WaitFor(kingDb)
    .WithReference(photos)
    .WaitFor(photos)
    .WithHttpHealthCheck("/health")
    .WithExternalHttpEndpoints();

var webfrontend = builder.AddViteApp("webfrontend", "../frontend")
    .WithBun()
    .WithReference(server)
    .WaitFor(server);

server.PublishWithContainerFiles(webfrontend, "wwwroot");

builder.Build().Run();
