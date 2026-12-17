// Copyright (C) 2026 PSA72
// Source code: https://github.com/PSA72/PdfEmbedXmlAPI
// Licensed under the GNU Affero General Public License v3.0 (AGPLv3)

using System.Diagnostics;
using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Filespec;
using iText.Kernel.XMP;
using iText.Kernel.XMP.Options;
using iText.Pdfa;
using PdfEmbedXmlAPI;


// Mini WebAPI
var builder = WebApplication.CreateBuilder(args);

// Limit concurrent Ghostscript processes to prevent CPU/RAM exhaustion
var maxConcurrency = builder.Configuration.GetValue<int>("PdfEmbedXmlAPI:MaxConcurrentJobs", 4);
builder.Services.AddSingleton(new SemaphoreSlim(maxConcurrency, maxConcurrency));

// Optional: Increase Kestrel max request body size to 50 MB to accommodate Base64 overhead
builder.WebHost.ConfigureKestrel(options =>
{
    options.Limits.MaxRequestBodySize = 50 * 1024 * 1024;
});

var app = builder.Build();

// Redirect HTTP requests to HTTPS automatically
app.UseHttpsRedirection();

// Route definitions
app.MapGet("/", () => "PdfEmbedXmlAPI");
app.MapGet("/health", GetHealthStatus);
app.MapGet("/about", GetAboutInfo);
app.MapPost("/PdfEmbedXml", HandlePdfEmbedXmlAsync);

app.Run();

// ============================================================================
// Endpoint Handlers
// ============================================================================

static IResult GetHealthStatus(SemaphoreSlim semaphore) => Results.Ok(new
{
    status = "healthy",
    availableSlots = semaphore.CurrentCount,
    timestampUtc = DateTime.UtcNow
});

static IResult GetAboutInfo() => Results.Ok(new
{
    service = "PdfEmbedXmlAPI",
    description = "E-Rechnung PDF/A-3u Microservice",
    license = "GNU Affero General Public License v3.0 (AGPLv3)",
    sourceCode = "https://github.com/PSA72/PdfEmbedXmlAPI"
});

static async Task<IResult> HandlePdfEmbedXmlAsync(HttpRequest httpRequest, PdfEmbedXmlRequest dto, SemaphoreSlim semaphore, IConfiguration configuration, CancellationToken ct)
{
    var gsPath = configuration["PdfEmbedXmlAPI:GhostscriptPath"] ?? @"C:\Program Files\gs\gs10.08.1\bin\gswin64c.exe";
    var apiKey = configuration["PdfEmbedXmlAPI:ApiKey"];

    // 1. Validate API key
    if (!String.IsNullOrEmpty(apiKey))
    {
        if (!httpRequest.Headers.TryGetValue("X-Api-Key", out var extractedKey) || extractedKey != apiKey)
        {
            return Results.Json(
                new PdfEmbedXmlResponse { Error = "Unauthorized: Invalid or missing X-Api-Key header." },
                statusCode: StatusCodes.Status401Unauthorized);
        }
    }

    // 2. Validate payload presence
    if (String.IsNullOrWhiteSpace(dto.PdfBase64) || String.IsNullOrWhiteSpace(dto.XmlBase64))
    {
        return Results.BadRequest(new PdfEmbedXmlResponse { Error = "Both PdfBase64 and XmlBase64 fields are required." });
    }

    // 3. Decode Base64 strings
    byte[] pdfBytes, xmlBytes;
    try
    {
        pdfBytes = Convert.FromBase64String(dto.PdfBase64);
    }
    catch
    {
        return Results.BadRequest(new PdfEmbedXmlResponse { Error = "Invalid Base64 format in PdfBase64." });
    }

    try
    {
        xmlBytes = Convert.FromBase64String(dto.XmlBase64);
    }
    catch
    {
        return Results.BadRequest(new PdfEmbedXmlResponse { Error = "Invalid Base64 format in XmlBase64." });
    }

    // 4. Acquire concurrency slot
    if (!await semaphore.WaitAsync(TimeSpan.FromSeconds(30), ct))
    {
        return Results.Json(
            new PdfEmbedXmlResponse { Error = "Service is busy processing other requests. Please retry later." },
            statusCode: StatusCodes.Status503ServiceUnavailable);
    }

    var workDir = Path.Combine(Path.GetTempPath(), "PdfEmbedXml_" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(workDir);

    try
    {
        var rawPdfPath = Path.Combine(workDir, "raw.pdf");
        var pdfA3Path = Path.Combine(workDir, "pdfa3.pdf");

        await File.WriteAllBytesAsync(rawPdfPath, pdfBytes, ct);

        // 5. Convert to PDF/A-3 via Ghostscript
        var (Success, ErrorMessage) = await ConvertToPdfA3Async(gsPath, rawPdfPath, pdfA3Path, ct);
        if (!Success)
        {
            return Results.Json(
                new PdfEmbedXmlResponse { Error = ErrorMessage },
                statusCode: StatusCodes.Status500InternalServerError);
        }

        // 6. Embed XML with iText 9
        var resp = await EmbedXmlInPdfA(pdfA3Path, xmlBytes, ct);

        if (!String.IsNullOrWhiteSpace(resp.Error))
        {
            return Results.Json(
                new PdfEmbedXmlResponse { Error = resp.Error },
                statusCode: StatusCodes.Status500InternalServerError);
        }
        else
        {
            return Results.Ok(resp);
        }
    }
    catch (OperationCanceledException)
    {
        return Results.Json(
            new PdfEmbedXmlResponse { Error = "Request timed out or was cancelled by the client." },
            statusCode: StatusCodes.Status408RequestTimeout);
    }
    catch (Exception ex)
    {
        return Results.UnprocessableEntity(new PdfEmbedXmlResponse { Error = $"Failed to generate E-Rechnung: {ex.Message}" });
    }
    finally
    {
        semaphore.Release();
        if (Directory.Exists(workDir))
        {
            try { Directory.Delete(workDir, recursive: true); }
            catch { }
        }
    }
}

static async Task<(bool Success, string? ErrorMessage)> ConvertToPdfA3Async(string gsExecutablePath, string inputPdfPath, string outputPdfPath, CancellationToken ct)
{
    if (!File.Exists(gsExecutablePath))
        return (false, "Ghostscript executable was not found at the configured path.");

    var args = $"-dPDFA=3 -dBATCH -dNOPAUSE -dNOOUTERSAVE -dNumRenderingThreads=2 " +
               $"-sColorConversionStrategy=UseDeviceIndependentColor " +
               $"-sDEVICE=pdfwrite -dPDFACompatibilityPolicy=1 " +
               $"-sOutputFile=\"{outputPdfPath}\" \"{inputPdfPath}\"";

    var psi = new ProcessStartInfo
    {
        FileName = gsExecutablePath,
        Arguments = args,
        RedirectStandardError = true,
        UseShellExecute = false,
        CreateNoWindow = true
    };

    using var process = Process.Start(psi);
    if (process is null)
        return (false, "Failed to start the Ghostscript process.");

    using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
    timeoutCts.CancelAfter(TimeSpan.FromSeconds(30));
    var standardErrorTask = process.StandardError.ReadToEndAsync(CancellationToken.None);

    try
    {
        await process.WaitForExitAsync(timeoutCts.Token);
    }
    catch (OperationCanceledException)
    {
        process.Kill(entireProcessTree: true);
        await process.WaitForExitAsync(CancellationToken.None);
        await standardErrorTask;

        if (ct.IsCancellationRequested)
        {
            throw;  // catch in HandlePdfEmbedXmlAsync
        }

        return (false, "Ghostscript conversion timed out after 30 seconds.");
    }

    var stdErr = await standardErrorTask;
    if (process.ExitCode != 0 || !File.Exists(outputPdfPath))
    {
        return (false, $"Ghostscript failed with exit code {process.ExitCode}: {stdErr}");
    }

    return (true, null);
}

static async Task<PdfEmbedXmlResponse> EmbedXmlInPdfA(string pdfA3Path, byte[] xmlBytes, CancellationToken ct)
{
    PdfEmbedXmlResponse ret = new();

    try
    {
        if (!File.Exists(pdfA3Path))
        {
            ret.Error = "PDF/A-3 file does not exist\r\n";
            return ret;
        }
        byte[] pdfBytes = await File.ReadAllBytesAsync(pdfA3Path, ct);
        if (pdfBytes.LongLength == 0)
        {
            ret.Error = "PDF/A-3 file is empty\r\n";
            return ret;
        }
        if ((xmlBytes == null) || (xmlBytes.LongLength == 0))
        {
            ret.Error = "ZUGFeRD XML file is empty\r\n";
            return ret;
        }

        // Create new PDF/A-3
        {
            using MemoryStream outputPdfStream = new();
            using var pdfWriter = new PdfWriter(outputPdfStream);
            pdfWriter.SetCloseStream(false);
            using var iccStream = new MemoryStream(IccProfile.IccProfileBytes);
            using var transformedPdfADoc = new PdfADocument(pdfWriter, PdfAConformance.PDF_A_3U, new PdfOutputIntent("Custom", "", "http://www.color.org", "sRGB2014", iccStream));

            // Copy pages from original PDF
            {
                using var inputPdfStream = new MemoryStream(pdfBytes);
                using var pdfReader = new PdfReader(inputPdfStream);
                using var originalPdfDoc = new PdfDocument(pdfReader);
                originalPdfDoc.CopyPagesTo(1, originalPdfDoc.GetNumberOfPages(), transformedPdfADoc);
            }

            // Update XMP Metadata
            XMPMeta xmp = CreateValidXmp(transformedPdfADoc);
            transformedPdfADoc.SetXmpMetadata(xmp);

            // Embed XML into PDF
            PdfFileSpec xmlFileSpec = PdfFileSpec.CreateEmbeddedFileSpec(
                transformedPdfADoc,
                xmlBytes,
                "ZUGFeRD invoice",
                "factur-x.xml",
                new PdfName("application/xml"),
                new PdfDictionary([new KeyValuePair<PdfName, PdfObject>(PdfName.ModDate, new PdfDate().GetPdfObject())]),
                PdfName.Alternative);
            transformedPdfADoc.AddFileAttachment("factur-x.xml", xmlFileSpec);
            transformedPdfADoc.GetCatalog().Put(PdfName.AF, new PdfArray { xmlFileSpec.GetPdfObject().GetIndirectReference() });

            // Finalize PDF/A-3
            transformedPdfADoc.Close();

            // Assign the resulting PDF to the data transfer object
            ret.PdfBase64 = Convert.ToBase64String(outputPdfStream.GetBuffer(), 0, (int)outputPdfStream.Length);
        }
    }
    catch (OperationCanceledException)
    {
        throw; // catch in HandlePdfEmbedXmlAsync
    }
    catch (Exception ex)
    {
        ret.Error = "Exception in EmbedXmlInPdfA\r\n";
        if (!String.IsNullOrWhiteSpace(ex.Message))
        {
            ret.Error += ex.Message + "\r\n";
        }
        if ((ex.InnerException != null) && (!String.IsNullOrWhiteSpace(ex.InnerException.Message)))
        {
            ret.Error += ex.InnerException.Message + "\r\n";
        }
    }

    return ret;
}

static XMPMeta CreateValidXmp(PdfADocument pdfDoc)
{
    XMPMeta xmp = pdfDoc.GetXmpMetadata(true);
    string zugferdNamespace = "urn:factur-x:pdfa:CrossIndustryDocument:invoice:1p0#";
    string zugferdPrefix = "fx";
    XMPMetaFactory.GetSchemaRegistry().RegisterNamespace(zugferdNamespace, zugferdPrefix);

    xmp.SetProperty(zugferdNamespace, "DocumentType", "INVOICE");
    xmp.SetProperty(zugferdNamespace, "Version", "1.0");
    xmp.SetProperty(zugferdNamespace, "ConformanceLevel", "EXTENDED");
    xmp.SetProperty(zugferdNamespace, "DocumentFileName", "factur-x.xml");

    var bagOptions = new PropertyOptions(PropertyOptions.ARRAY);
    xmp.SetProperty(XMPConst.NS_PDFA_EXTENSION, "schemas", null, bagOptions);

    string bagPath = "pdfaExtension:schemas";

    int newItemIndex = xmp.CountArrayItems(XMPConst.NS_PDFA_EXTENSION, bagPath) + 1;
    string newItemPath = bagPath + "[" + newItemIndex + "]";

    var structOptions = new PropertyOptions(PropertyOptions.STRUCT);
    xmp.SetProperty(XMPConst.NS_PDFA_EXTENSION, newItemPath, null, structOptions);

    xmp.SetStructField(XMPConst.NS_PDFA_EXTENSION, newItemPath, XMPConst.NS_PDFA_SCHEMA, "schema", "Factur-X PDFA Extension Schema");
    xmp.SetStructField(XMPConst.NS_PDFA_EXTENSION, newItemPath, XMPConst.NS_PDFA_SCHEMA, "namespaceURI", zugferdNamespace);
    xmp.SetStructField(XMPConst.NS_PDFA_EXTENSION, newItemPath, XMPConst.NS_PDFA_SCHEMA, "prefix", "fx");

    string seqPath = newItemPath + "/pdfaSchema:property";
    var seqOptions = new PropertyOptions(PropertyOptions.ARRAY_ORDERED);
    xmp.SetProperty(XMPConst.NS_PDFA_EXTENSION, seqPath, null, seqOptions);

    string firstSeqItemPath = seqPath + "[1]";
    string secondSeqItemPath = seqPath + "[2]";
    string thirdSeqItemPath = seqPath + "[3]";
    string fourthSeqItemPath = seqPath + "[4]";

    xmp.SetProperty(XMPConst.NS_PDFA_EXTENSION, firstSeqItemPath, null, structOptions);
    xmp.SetStructField(XMPConst.NS_PDFA_EXTENSION, firstSeqItemPath, XMPConst.NS_PDFA_PROPERTY, "name", "DocumentFileName");
    xmp.SetStructField(XMPConst.NS_PDFA_EXTENSION, firstSeqItemPath, XMPConst.NS_PDFA_PROPERTY, "valueType", "Text");
    xmp.SetStructField(XMPConst.NS_PDFA_EXTENSION, firstSeqItemPath, XMPConst.NS_PDFA_PROPERTY, "category", "external");
    xmp.SetStructField(XMPConst.NS_PDFA_EXTENSION, firstSeqItemPath, XMPConst.NS_PDFA_PROPERTY, "description", "The name of the embedded XML document");

    xmp.SetProperty(XMPConst.NS_PDFA_EXTENSION, secondSeqItemPath, null, structOptions);
    xmp.SetStructField(XMPConst.NS_PDFA_EXTENSION, secondSeqItemPath, XMPConst.NS_PDFA_PROPERTY, "name", "DocumentType");
    xmp.SetStructField(XMPConst.NS_PDFA_EXTENSION, secondSeqItemPath, XMPConst.NS_PDFA_PROPERTY, "valueType", "Text");
    xmp.SetStructField(XMPConst.NS_PDFA_EXTENSION, secondSeqItemPath, XMPConst.NS_PDFA_PROPERTY, "category", "external");
    xmp.SetStructField(XMPConst.NS_PDFA_EXTENSION, secondSeqItemPath, XMPConst.NS_PDFA_PROPERTY, "description", "The type of the hybrid document in capital letters, e.g. INVOICE or ORDER");

    xmp.SetProperty(XMPConst.NS_PDFA_EXTENSION, thirdSeqItemPath, null, structOptions);
    xmp.SetStructField(XMPConst.NS_PDFA_EXTENSION, thirdSeqItemPath, XMPConst.NS_PDFA_PROPERTY, "name", "Version");
    xmp.SetStructField(XMPConst.NS_PDFA_EXTENSION, thirdSeqItemPath, XMPConst.NS_PDFA_PROPERTY, "valueType", "Text");
    xmp.SetStructField(XMPConst.NS_PDFA_EXTENSION, thirdSeqItemPath, XMPConst.NS_PDFA_PROPERTY, "category", "external");
    xmp.SetStructField(XMPConst.NS_PDFA_EXTENSION, thirdSeqItemPath, XMPConst.NS_PDFA_PROPERTY, "description", "The actual version of the standard applying to the embedded XML document");

    xmp.SetProperty(XMPConst.NS_PDFA_EXTENSION, fourthSeqItemPath, null, structOptions);
    xmp.SetStructField(XMPConst.NS_PDFA_EXTENSION, fourthSeqItemPath, XMPConst.NS_PDFA_PROPERTY, "name", "ConformanceLevel");
    xmp.SetStructField(XMPConst.NS_PDFA_EXTENSION, fourthSeqItemPath, XMPConst.NS_PDFA_PROPERTY, "valueType", "Text");
    xmp.SetStructField(XMPConst.NS_PDFA_EXTENSION, fourthSeqItemPath, XMPConst.NS_PDFA_PROPERTY, "category", "external");
    xmp.SetStructField(XMPConst.NS_PDFA_EXTENSION, fourthSeqItemPath, XMPConst.NS_PDFA_PROPERTY, "description", "The conformance level of the embedded XML document");

    return xmp;
}

namespace PdfEmbedXmlAPI
{
    // Data transfer object for the request
    public class PdfEmbedXmlRequest
    {
        public string? PdfBase64 { get; set; } = null;
        public string? XmlBase64 { get; set; } = null;
    }

    // Data transfer object for the response
    public class PdfEmbedXmlResponse
    {
        public string? PdfBase64 { get; set; } = null;
        public string? Error { get; set; } = null;
    }
}

// Icc-Profile caching
internal static class IccProfile
{
    private static byte[]? _iccBytes = null;
    public static byte[] IccProfileBytes
    {
        get
        {
            string iccPath = Path.Combine(AppContext.BaseDirectory, "sRGB2014.icc");
            _iccBytes ??= File.ReadAllBytes(iccPath);
            return _iccBytes;
        }
    }
}
