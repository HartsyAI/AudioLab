using AudioLab.Server;

WebApplication app = ServerHost.Build(args, configureServices: services => services.AddHostedService<ChildLifetime>());
await app.RunAsync();
