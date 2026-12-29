using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace TypeFlow.UpdateSigner;

internal static class Program
{
    private static int Main(string[] args)
    {
        try
        {
            if (args.Length == 0)
            {
                PrintUsage();
                return 2;
            }
            return args[0].ToLowerInvariant() switch
            {
                "keygen" => KeyGen(args),
                "sign" => Sign(args),
                "verify" => Verify(args),
                "manifest" => Manifest(args),
                _ => Unknown()
            };
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("ERROR: " + ex.Message);
            return 1;
        }
    }

    private static int Unknown()
    {
        PrintUsage();
        return 2;
    }

    private static void PrintUsage()
    {
        Console.Error.WriteLine("Usage:");
        Console.Error.WriteLine("  UpdateSigner keygen --private <base64-pkcs8-file> --public <base64-spki-file>");
        Console.Error.WriteLine("  UpdateSigner sign [--key <base64-pkcs8-file>] --manifest <json> --sig <file>  (or TYPEFIXER_UPDATE_SIGN_KEY)");
        Console.Error.WriteLine("  UpdateSigner verify --public <base64-spki-file> --manifest <json> --sig <file>");
        Console.Error.WriteLine("  UpdateSigner manifest --version <x.y.z> --repo <owner/repo> --installer <exe> --portable <zip> [--notes <text>] --out <json>");
    }

    private static string? Option(string[] args, string name)
    {
        for (int i = 1; i + 1 < args.Length; i++)
            if (args[i].Equals(name, StringComparison.OrdinalIgnoreCase)) return args[i + 1];
        return null;
    }

    private static string Require(string[] args, string name) =>
        Option(args, name) ?? throw new ArgumentException("Missing required option: " + name);

    private static int KeyGen(string[] args)
    {
        string privatePath = Require(args, "--private");
        string publicPath = Require(args, "--public");
        using RSA rsa = RSA.Create(4096);
        string privateBase64 = Convert.ToBase64String(rsa.ExportPkcs8PrivateKey());
        string publicBase64 = Convert.ToBase64String(rsa.ExportSubjectPublicKeyInfo());
        WriteText(privatePath, privateBase64);
        WriteText(publicPath, publicBase64);
        Console.WriteLine("Generated RSA-4096 key pair. Public key written to " + publicPath);
        Console.WriteLine("Keep the private key file secret and store its contents as the UPDATE_SIGNING_KEY GitHub secret.");
        return 0;
    }

    private static int Sign(string[] args)
    {
        string? keyPath = Option(args, "--key");
        string manifestPath = Require(args, "--manifest");
        string sigPath = Require(args, "--sig");
        string keyText;
        if (!string.IsNullOrWhiteSpace(keyPath))
        {
            keyText = File.ReadAllText(keyPath).Trim();
        }
        else
        {
            string? envKey = Environment.GetEnvironmentVariable("TYPEFIXER_UPDATE_SIGN_KEY");
            if (string.IsNullOrWhiteSpace(envKey))
                throw new ArgumentException("Provide --key <file> or set TYPEFIXER_UPDATE_SIGN_KEY.");
            keyText = envKey.Trim();
        }
        if (keyText.StartsWith("-----BEGIN", StringComparison.Ordinal))
        {
            using RSA pemRsa = RSA.Create();
            pemRsa.ImportFromPem(keyText);
            byte[] pemSig = pemRsa.SignData(File.ReadAllBytes(manifestPath), HashAlgorithmName.SHA256, RSASignaturePadding.Pss);
            WriteText(sigPath, Convert.ToBase64String(pemSig));
            return 0;
        }
        byte[] keyBytes = Convert.FromBase64String(keyText);
        using RSA rsa = RSA.Create();
        rsa.ImportPkcs8PrivateKey(keyBytes, out _);
        byte[] manifest = File.ReadAllBytes(manifestPath);
        byte[] signature = rsa.SignData(manifest, HashAlgorithmName.SHA256, RSASignaturePadding.Pss);
        WriteText(sigPath, Convert.ToBase64String(signature));
        return 0;
    }

    private static int Verify(string[] args)
    {
        string publicPath = Require(args, "--public");
        string manifestPath = Require(args, "--manifest");
        string sigPath = Require(args, "--sig");
        using RSA rsa = RSA.Create();
        rsa.ImportSubjectPublicKeyInfo(Convert.FromBase64String(File.ReadAllText(publicPath).Trim()), out _);
        byte[] signature = Convert.FromBase64String(File.ReadAllText(sigPath).Trim());
        bool ok = rsa.VerifyData(File.ReadAllBytes(manifestPath), signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pss);
        Console.WriteLine(ok ? "UPDATE_MANIFEST_SIGNATURE=VALID" : "UPDATE_MANIFEST_SIGNATURE=INVALID");
        return ok ? 0 : 1;
    }

    private static int Manifest(string[] args)
    {
        string version = Require(args, "--version");
        string repo = Require(args, "--repo");
        string installer = Require(args, "--installer");
        string portable = Require(args, "--portable");
        string output = Require(args, "--out");
        string notes = Option(args, "--notes") ?? string.Empty;
        if (!Version.TryParse(version, out Version? parsed) || parsed.Build < 0)
            throw new ArgumentException("Version must be x.y.z");
        if (!System.Text.RegularExpressions.Regex.IsMatch(repo, @"^[A-Za-z0-9](?:[A-Za-z0-9-]{0,37}[A-Za-z0-9])?/[A-Za-z0-9._-]{1,100}$"))
            throw new ArgumentException("Repository must be owner/repo");
        string tag = "v" + parsed.Major + "." + parsed.Minor + "." + parsed.Build;
        var manifest = new ManifestDto
        {
            Schema = 1,
            Version = parsed.Major + "." + parsed.Minor + "." + parsed.Build,
            Tag = tag,
            PublishedAt = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
            ReleaseUrl = "https://github.com/" + repo + "/releases/tag/" + tag,
            Notes = notes,
            Installer = Asset(installer),
            Portable = Asset(portable)
        };
        var options = new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DefaultIgnoreCondition = JsonIgnoreCondition.Never
        };
        WriteText(output, JsonSerializer.Serialize(manifest, options) + "\n");
        return 0;
    }

    private static AssetDto Asset(string path)
    {
        if (!File.Exists(path)) throw new FileNotFoundException("Asset not found: " + path);
        var info = new FileInfo(path);
        using FileStream stream = File.OpenRead(path);
        return new AssetDto
        {
            Name = info.Name,
            Sha256 = Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant(),
            Size = info.Length
        };
    }

    private static void WriteText(string path, string text)
    {
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllText(path, text, new UTF8Encoding(false));
    }

    private sealed class ManifestDto
    {
        public int Schema { get; set; }
        public string Version { get; set; } = "";
        public string Tag { get; set; } = "";
        public string PublishedAt { get; set; } = "";
        public string ReleaseUrl { get; set; } = "";
        public string Notes { get; set; } = "";
        public AssetDto? Installer { get; set; }
        public AssetDto? Portable { get; set; }
    }

    private sealed class AssetDto
    {
        public string Name { get; set; } = "";
        public string Sha256 { get; set; } = "";
        public long Size { get; set; }
    }
}
