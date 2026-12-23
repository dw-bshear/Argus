namespace Argus.Tests;
public class PackageBatchTests
{
    [Fact] public void Controlled_schema_setup_and_protected_configuration_exist()
    {
        var root=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../../"));
        var source=File.ReadAllText(Path.Combine(root,"Argus.Web/Program.cs"));
        Assert.Contains("--initialize-database",source); Assert.Contains("--write-schema",source); Assert.Contains("DefaultConnectionFile",source);
        var project=File.ReadAllText(Path.Combine(root,"Argus.Web/Argus.Web.csproj")); Assert.Contains("wwwroot/map-tiles/**",project);
        Assert.Contains("<RuntimeIdentifiers>win-x64</RuntimeIdentifiers>", project);
    }
    [Fact] public async Task Setup_overrides_conflicting_environment_and_restores_it_in_real_subprocess()
    {
        var root=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../../"));
        var temporary=Path.Combine(Path.GetTempPath(),"argus-env-"+Guid.NewGuid()); Directory.CreateDirectory(temporary);
        try
        {
            var connection=Path.Combine(temporary,"model.txt");
            await File.WriteAllTextAsync(connection,"Server=localhost;Database=Argus;Integrated Security=True;Encrypt=True");
            var schema=Path.Combine(temporary,"schema.sql");
            var script=Path.Combine(temporary,"probe.ps1");
            var assembly=Path.Combine(root,"Argus.Web/bin/Release/net9.0");
            await File.WriteAllTextAsync(script,$$"""
                $ErrorActionPreference='Stop'
                $env:DOTNET_ENVIRONMENT='Development'
                $env:ASPNETCORE_ENVIRONMENT='Development'
                $env:Demo__SeedData='true'
                $dotnetHost = (Get-Command dotnet -CommandType Application | Select-Object -First 1).Source
                function dotnet {
                    param($assembly,$action)
                    if ($env:DOTNET_ENVIRONMENT -ne 'Production' -or $env:ASPNETCORE_ENVIRONMENT -ne 'Production' -or $env:Demo__SeedData -ne 'false') { throw 'Unsafe inherited environment' }
                    & $dotnetHost $assembly --write-schema '{{schema}}'
                }
                & '{{root}}/tools/Initialize-ArgusDatabase.ps1' -AppPath '{{assembly}}' -ConnectionStringFile '{{connection}}' -KeyRingPath '{{temporary}}/keys'
                if ($env:DOTNET_ENVIRONMENT -ne 'Development' -or $env:ASPNETCORE_ENVIRONMENT -ne 'Development' -or $env:Demo__SeedData -ne 'true') { throw 'Environment not restored' }
                """);
            using var process=new System.Diagnostics.Process { StartInfo=new("pwsh") { RedirectStandardError=true,RedirectStandardOutput=true,UseShellExecute=false } };
            process.StartInfo.ArgumentList.Add("-NoProfile");process.StartInfo.ArgumentList.Add("-File");process.StartInfo.ArgumentList.Add(script);
            process.Start(); var output=process.StandardOutput.ReadToEndAsync();var error=process.StandardError.ReadToEndAsync();
            using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(30));
            try { await process.WaitForExitAsync(deadline.Token); } finally { if(!process.HasExited)process.Kill(true); }
            Assert.True(process.ExitCode==0,await error); await output;
            Assert.Contains("CREATE TABLE",await File.ReadAllTextAsync(schema));
        }
        finally { Directory.Delete(temporary,true); }
    }
    [Fact] public void Package_overrides_both_environment_names_and_demo_seed()
    {
        var root=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../../"));
        var script=File.ReadAllText(Path.Combine(root,"tools/package-windows.py"));
        Assert.Contains("env['DOTNET_ENVIRONMENT'] = 'Production'",script);
        Assert.Contains("env['Demo__SeedData'] = 'false'",script);
    }
    [Fact] public void Windows_package_script_contains_publish_manifest_and_checksums()
    {
        var root=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../../"));
        var path=Path.Combine(root,"tools/package-windows.py"); Assert.True(File.Exists(path),"Reproducible package script missing");
        var script=File.ReadAllText(path); Assert.Contains("win-x64",script); Assert.Contains("SHA256SUMS",script); Assert.Contains("package-manifest.json",script);
        Assert.Contains("README.txt.gz", script);
    }
}
