# Welfare Razor compilation regression check

Run `dotnet build inventory/tests/HrmWelfareRazorCompile/HrmWelfareRazorCompile.csproj` from the project root. The project links the actual three welfare Razor source files and the branch access page and uses small stubs for their external services/date component; it verifies Razor/C# compilation and the components' declared parameters, not application integration or runtime behavior.
