@echo off
setlocal
set _currentpath=%~dp0
pushd "%_currentpath%"

if exist TempNuGet rd /S /Q TempNuGet
md TempNuGet\lib\net10.0

copy ..\LibTessCore\bin\Release\net10.0 TempNuGet\lib\net10.0
copy ..\LibTessCore\bin\ReleaseDouble\net10.0 TempNuGet\lib\net10.0

pushd TempNuGet
nuget spec -force -a lib\net10.0\LibTessCore.dll
nuget spec -force -a lib\net10.0\LibTessCore.Double.dll
python ..\PackageNuGet.py
nuget pack LibTessCore.nuspec -Symbols -SymbolPackageFormat snupkg
nuget pack LibTessCore.Double.nuspec -Symbols -SymbolPackageFormat snupkg
popd

popd
