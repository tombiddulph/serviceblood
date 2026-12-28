var builder = DistributedApplication.CreateBuilder(args);

var directory = Path.GetFullPath("../../../.blood", builder.AppHostDirectory);
var executable = Path.Combine(directory, "serviceblood");
if (!File.Exists(executable))
    throw new FileNotFoundException("Run bash samples/aspire/run.sh to build ServiceBlood.", executable);

var broker = builder.AddExecutable("serviceblood", executable, directory)
    .WithEnvironment("SB_HOST", "127.0.0.1")
    .WithEnvironment("SB_QUEUE", "orders")
    .WithEndpoint(name: "amqp", scheme: "tcp", env: "SB_PORT")
    .WithHttpEndpoint(env: "SB_HEALTH_PORT")
    .WithHttpHealthCheck("/health");

var port = broker.GetEndpoint("amqp").Property(EndpointProperty.Port);
var connection = ReferenceExpression.Create(
    $"Endpoint=sb://127.0.0.1:{port};SharedAccessKeyName=RootManageSharedAccessKey;SharedAccessKey=SAS_KEY_VALUE;UseDevelopmentEmulator=true;");

builder.AddProject<Projects.Receiver>("receiver")
    .WithEnvironment("SERVICEBLOOD_CONNECTION", connection)
    .WaitFor(broker);

builder.AddProject<Projects.Sender>("sender")
    .WithEnvironment("SERVICEBLOOD_CONNECTION", connection)
    .WaitFor(broker);

builder.Build().Run();
