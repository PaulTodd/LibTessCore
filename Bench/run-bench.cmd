@echo off
rem Interleaved three-way benchmark: local LibTessCore build vs the published
rem legacy LibTessDotNet NuGet package vs Poly2Tri.
setlocal
pushd "%~dp0"
dotnet build LibTessCore.Bench -c Release --nologo -v q || (echo Build failed. & popd & exit /b 1)
"LibTessCore.Bench\bin\Release\net10.0\LibTessCore.Bench.exe" all
popd
