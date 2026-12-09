# Why each Depends entry is there (checked on the linux-x64 publish, Debian 13, 8 Dec 2026)

Direct ELF dependencies (readelf -d NEEDED and ldd over all 74 ELF files in the publish):
- libc6 (>= 2.27): libc, libm, libdl, libpthread, librt, ld-linux; highest symbol version GLIBC_2.27 (objdump -T).
- libgcc-s1, libstdc++6 (>= 6): libgcc_s.so.1, libstdc++.so.6; highest GLIBCXX_3.4.22 (GCC 6).
- libfontconfig1: libSkiaSharp.so needs libfontconfig.so.1 (it brings freetype, expat, png, brotli, bz2, zlib, which
  ldd also lists).
- liblttng-ust.so.0 (libcoreclrtraceptprovider.so) is not listed: the runtime loads that provider only when present.

Loaded at run time with dlopen / P/Invoke, so ldd does not show them (names read from the binaries with strings):
- libx11-6, libice6, libsm6, libxcursor1, libxext6, libxfixes3, libxi6, libxrandr2: Avalonia.X11.dll imports
  libX11.so.6, libICE.so.6, libSM.so.6, libXcursor.so.1, libXext.so.6, libXfixes.so.3, libXi.so.6, libXrandr.so.2.
- libssl3t64 | libssl3: libSystem.Security.Cryptography.Native.OpenSsl.so loads libssl.so.3 (OPC UA certificates in
  the Server, TLS).
- libicu76 | libicu74 | libicu72 | libicu70: the Emulator's runtimeconfig does not set invariant globalization, so
  libSystem.Globalization.Native.so loads libicuuc / libicui18n. (The other apps run with invariant globalization.)
  These are the libicu package names of Debian 13, Ubuntu 24.04, Debian 12 and Ubuntu 22.04.

Recommends, not Depends: Avalonia.X11.dll and Avalonia.OpenGL.dll also import libGL.so.1, libEGL.so.1 and
libgtk-3.so.0. Avalonia uses them for GPU rendering and the GTK file dialog fallback; this has not been tested on a
machine without them.

View (added 8 Dec 2026): the View publish has the same native libraries as Logic (libSkiaSharp, libHarfBuzzSharp and the .NET runtime
libraries; ldd shows none missing except the optional lttng provider above), the same Avalonia X11 imports, and its runtimeconfig sets invariant
globalization, so View adds no Depends entry.

libplctag: the libplctag NuGet package ships its native library inside the publish; no system package.
