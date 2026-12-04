// Local orchestration only (no deployment). The database is SQL Server LocalDB on this machine
// (Docker is not required); the Aspire dashboard shows traces, logs and metrics.
var builder = DistributedApplication.CreateBuilder(args);

builder.AddProject<Projects.Car_Api>("car-api", launchProfileName: "https")
    .WithHttpHealthCheck("/health/ready");

builder.Build().Run();
