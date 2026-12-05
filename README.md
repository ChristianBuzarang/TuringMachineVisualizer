# Turing Studio

An interactive Blazor WebAssembly visualizer for deterministic Turing machines.
It includes ready-to-run examples, a machine editor, a step-by-step tape view,
state-graph visualization, and optional Supabase-backed sign-in and saving.

## Run locally

```bash
dotnet restore
dotnet run
```

The simulator runs without cloud configuration. To enable authentication and
saved machines, copy `wwwroot/appsettings.Example.json` to
`wwwroot/appsettings.json` and provide the **public** Supabase URL and anon key.
The actual settings file is intentionally ignored by Git.

## Production build and deployment

```bash
dotnet publish -c Release -o ./publish
```

Deploy the contents of `publish/wwwroot` to any static host. Configure the host
to rewrite unknown routes to `index.html` so `/auth` and `/not-found` continue
to work when opened directly. If Supabase is enabled, add its production URL and
the deployed site's URL to Supabase Auth's allowed redirect URLs.

## Main capabilities

- Step, run, pause, reset, and step backward through deterministic machines.
- Inspect the active transition, execution log, tape cells, and state graph.
- Build custom machines with duplicate-transition validation.
- Work with single or multiple delimited inputs and validate symbols against Σ.
- Use the included examples across computation, decision, search, optimization,
  counting, and transduction problem categories.
