var builder = DistributedApplication.CreateBuilder(args);

var api = builder.AddProject<Projects.Childcare_Api>("api")
    .WithHttpHealthCheck("/health");

builder.AddProject<Projects.Childcare_Web>("web")
    .WithExternalHttpEndpoints()
    .WithHttpHealthCheck("/health")
    .WithReference(api)
    .WaitFor(api);

builder.Build().Run();
