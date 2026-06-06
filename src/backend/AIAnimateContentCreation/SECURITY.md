# Local Secret Handling

Do not put real keys in `appsettings.json`, `appsettings.Development.json`, `launchSettings.json`, or committed source files.

Use ASP.NET Core user secrets for local development:

```powershell
dotnet user-secrets set "OpenAI:ApiKey" "<openai-key>"
dotnet user-secrets set "Unsplash:AccessKey" "<unsplash-key>"
dotnet user-secrets set "Pexels:ApiKey" "<pexels-key>"
dotnet user-secrets set "Pixabay:ApiKey" "<pixabay-key>"
dotnet user-secrets set "Instagram:AppId" "<instagram-app-id>"
dotnet user-secrets set "Instagram:AppSecret" "<instagram-app-secret>"
dotnet user-secrets set "YouTube:ClientId" "<youtube-client-id>"
dotnet user-secrets set "YouTube:ClientSecret" "<youtube-client-secret>"
```

Or use environment variables with double underscores for nested configuration:

```powershell
$env:OpenAI__ApiKey = "<openai-key>"
$env:Unsplash__AccessKey = "<unsplash-key>"
$env:Pexels__ApiKey = "<pexels-key>"
$env:Pixabay__ApiKey = "<pixabay-key>"
$env:Instagram__AppId = "<instagram-app-id>"
$env:Instagram__AppSecret = "<instagram-app-secret>"
$env:YouTube__ClientId = "<youtube-client-id>"
$env:YouTube__ClientSecret = "<youtube-client-secret>"
```

`appsettings.Development.json` is ignored by Git. Keep only placeholders there if you create a local copy from `appsettings.Development.example.json`.

If a real key was ever present in the repository or shared in chat, rotate it with the provider even after removing it from the file.
