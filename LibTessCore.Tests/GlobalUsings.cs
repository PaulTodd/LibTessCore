// Precision alias for the few tests that need Real literals directly.
#if DOUBLE
global using Real = System.Double;
#else
global using Real = System.Single;
#endif
