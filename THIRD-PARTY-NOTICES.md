# Third-Party Software Notices

This project incorporates or invokes the following third-party open-source software components. The respective copyright notices and license terms are listed below.

## 1. Ghostscript

- **Website:** <https://ghostscript.com>
- **Copyright:** Copyright © Artifex Software, Inc.
- **License:** GNU Affero General Public License v3.0 (AGPLv3) / Commercial License
- **Usage:** Invoked externally as an unmodified command-line executable (`gswin64c.exe`) to normalize standard PDF documents into PDF/A-3u format. Ghostscript binaries are not distributed in this repository and must be installed separately on the host system.

## 2. iText Core (iText 9)

- **Website:** <https://itextpdf.com>
- **NuGet Package:** `itext`
- **Copyright:** Copyright © iText Group NV
- **License:** GNU Affero General Public License v3.0 (AGPLv3) / Commercial License
- **Usage:** Linked as a NuGet dependency for PDF/A-3 manipulation, XML file attachment, and XMP metadata generation.

## 3. Bouncy Castle Cryptography (via iText Adapter)

- **Website:** <https://bouncycastle.org>
- **NuGet Package:** `itext.bouncy-castle-adapter` / `BouncyCastle.Cryptography`
- **Copyright:** Copyright © The Legion of the Bouncy Castle Inc.
- **License:** MIT License
- **Usage:** Cryptographic primitives required by iText Core.


## 4. ICC sRGB2014 Color Profile (sRGB2014.icc)

- **Website:** <https://www.color.org/srgbprofiles.xalter>
- **Copyright:** Copyright © International Color Consortium (ICC)
- **License:** Royalty-free / Unrestricted use license (ICC sRGB Profile Terms of Use)
- **Usage:** Bundled ICC color profile embedded into the PDF/A-3u OutputIntent dictionary to ensure device-independent color reproduction.


## 5. .NET Runtime & ASP.NET Core

- **Website:** <https://dotnet.microsoft.com>
- **Copyright:** Copyright © .NET Foundation and Contributors
- **License:** MIT License
- **Usage:** Target application framework and web server runtime.