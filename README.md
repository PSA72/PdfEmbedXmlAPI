# PdfEmbedXmlAPI
**E-Rechnung PDF/A-3u Microservice**

A lightweight ASP.NET Core (.NET 10) web service designed for Windows IIS that converts standard PDF invoices into archival PDF/A-3u documents and embeds structured ZUGFeRD / Factur-X XML data to produce compliant German E-Rechnung files.

## Features

- PDF/A-3u Normalization: Uses Ghostscript to embed missing fonts, normalize color spaces, and ensure strict archival compliance.
- XML & Metadata Embedding: Uses iText 9 to attach the ZUGFeRD/Factur-X XML payload (factur-x.xml / xrechnung.xml) with proper /AFRelationship tags and XMP extension schemas.
- Concurrency Control: Built-in request queuing (SemaphoreSlim) and process timeouts to prevent CPU/memory exhaustion under multi-user intranet load.
- GDPR / DSGVO Friendly: Processes files in isolated temporary directories and deletes them immediately after the response is sent.

## Prerequisites

- OS: Windows Server (with IIS enabled) or Windows 10/11 for development.
- Runtime: .NET 10.0 SDK (for building) and ASP.NET Core 10.0 Hosting Bundle (for IIS deployment).
- Ghostscript: Ghostscript 64-bit (AGPL Release) installed on the host machine (e.g., C:\Program Files\gs\gs10.08.1\bin\gswin64c.exe).


## Configuration

Update `appsettings.json` (or configure environment variables in IIS) before running the service:

```json
{
  "PdfEmbedXmlAPI": {
    "GhostscriptPath": "C:\\Program Files\\gs\\gs10.08.1\\bin\\gswin64c.exe",
    "ApiKey": "CHANGE_ME_TO_A_SECURE_RANDOM_KEY",
    "MaxConcurrentJobs": 4
  }
}
```

- GhostscriptPath: Full path to the console executable gswin64c.exe.
- ApiKey: Secret key expected in the X-Api-Key HTTP header (leave empty to disable authentication in isolated environments).
- MaxConcurrentJobs: Maximum number of parallel Ghostscript processes allowed (recommended: 50% of logical CPU cores).

## IIS Deployment

1. Install the ASP.NET Core 10.0 Hosting Bundle and Ghostscript (64-bit) on your Windows Server.
2. Publish the application: `dotnet publish PdfEmbedXmlAPI/PdfEmbedXmlAPI.csproj -c Release -o C:\inetpub\wwwroot\PdfEmbedXmlAPI`
3. In IIS Manager, create a new Application Pool with .NET CLR Version set to No Managed Code.
4. Set Start Mode to AlwaysRunning and Idle Time-out (minutes) to 0 to avoid cold-start delays.
5. Ensure the IIS AppPool\PdfEmbedXmlAPI identity has read/execute permissions for gswin64c.exe and write permissions for the system Temp folder.

## API Usage

### Generate E-Rechnung

`POST /PdfEmbedXml`

Headers:

- Content-Type: application/json
- X-Api-Key: `<YourApiKey>`

Send the PDF and XML files as Base64 strings in the JSON body:

```json
{
  "pdfBase64": "<base64-encoded invoice PDF>",
  "xmlBase64": "<base64-encoded pre-generated CII XML>"
}
```

A successful response is JSON containing the generated PDF in its `pdfBase64` field. Decode that value to save the resulting PDF.

### Health & License Info

- `GET /health` - Returns service status and available concurrency slots.
- `GET /about` - Returns license information and source code location (in compliance with AGPLv3 Section 13).

## License & AGPLv3 Compliance

This project is licensed under the GNU Affero General Public License v3.0 (AGPLv3) — see the LICENSE file for details.

**Important Notice for Network Deployment (AGPLv3 Section 13):**  
If you modify this software and run it on a server where users or client applications interact with it over a network (including an internal network/intranet or SaaS), you must provide those users with access to the complete corresponding source code of your modified version. Please update the repository URL returned by the /about endpoint accordingly.

See THIRD-PARTY-NOTICES.md for third-party component licenses.