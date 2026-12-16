$ErrorActionPreference = 'Stop'

$project = Join-Path $PSScriptRoot 'src\Timtek.Fibbage.Web\Timtek.Fibbage.Web.csproj'
dotnet watch --project $project --launch-profile LocalOperator
exit $LASTEXITCODE
