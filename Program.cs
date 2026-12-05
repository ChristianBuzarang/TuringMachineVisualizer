using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using Supabase;
using TuringMachineVisualizer;
using TuringMachineVisualizer.Services;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<App>("#app");
builder.RootComponents.Add<HeadOutlet>("head::after");

builder.Services.AddScoped(_ => new HttpClient
{
    BaseAddress = new Uri(builder.HostEnvironment.BaseAddress),
});
builder.Services.AddScoped<LocalStorageSessionHandler>();

builder.Services.AddScoped(sp =>
{
    var config = sp.GetRequiredService<IConfiguration>();
    var url = config["Supabase:Url"];
    var key = config["Supabase:AnonKey"];
    var sessionHandler = sp.GetRequiredService<LocalStorageSessionHandler>();

    // Saving is an optional enhancement. The simulator must remain usable when
    // a deployment has not supplied its public Supabase settings yet.
    if (!Uri.TryCreate(url, UriKind.Absolute, out _) || string.IsNullOrWhiteSpace(key))
        return new SupabaseService(null, sessionHandler);

    var options = new SupabaseOptions
    {
        AutoConnectRealtime = false,
        SessionHandler = sessionHandler,
    };

    return new SupabaseService(new Client(url!, key, options), sessionHandler);
});

builder.Services.AddScoped<MachineStateService>();

var host = builder.Build();

try
{
    var supabase = host.Services.GetRequiredService<SupabaseService>();
    await supabase.InitializeAsync();
}
catch
{
    // Never block app startup if Supabase initialization fails (e.g. offline)
}

await host.RunAsync();
