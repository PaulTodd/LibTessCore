/*
** The single/double precision switch for the whole library.
** The DOUBLE define selects the LibTessCore.Double namespace and assembly;
** see the ReleaseDouble/DebugDouble configurations in LibTessCore.csproj.
*/
#if DOUBLE
global using Real = System.Double;
#else
global using Real = System.Single;
#endif
