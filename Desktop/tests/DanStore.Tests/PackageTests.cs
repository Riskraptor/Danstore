using System.Security.Cryptography;
using System.Text;
using DanStore.Core.Packages;

namespace DanStore.Tests;

/// <summary>Zip parsing, APPX signatures and block maps, bundle manifests and choosing a bundle's parts.</summary>
public sealed class PackageTests : IDisposable
{
    private static readonly TestSigner Signer = TestSigner.Create(TestPackages.Publisher);
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "danstore-tests", Guid.NewGuid().ToString("N"));

    public PackageTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private static (ZipEnd End, IReadOnlyList<ZipEntry> Entries) ReadZip(byte[] zip)
    {
        var tailStart = Math.Max(0, zip.Length - 65536);
        var end = ZipDirectory.ReadEnd(zip.AsSpan(tailStart), tailStart, zip.Length);
        var entries = ZipDirectory.ReadEntries(zip.AsSpan((int)end.CentralDirectoryOffset, (int)end.CentralDirectorySize), end);
        return (end, entries);
    }

    // ---- Zip ----

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Zip_directory_reads_stored_and_deflated_entries(bool zip64)
    {
        var writer = new ZipWriter(zip64);
        var text = Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("hello zip ", 5000)));
        var blob = RandomNumberGenerator.GetBytes(70_000);
        var (h1, l1, _) = writer.Add("Assets/text%20file.txt", text, deflate: true);
        var (h2, _, d2) = writer.Add("blob.bin", blob, deflate: false);
        var zip = writer.Finish(comment: "a comment at the end");

        var (end, entries) = ReadZip(zip);
        Assert.Equal(zip64, end.Zip64);
        Assert.Equal(2, end.EntryCount);
        Assert.Equal(2, entries.Count);
        var deflated = entries[0];
        Assert.Equal("Assets/text%20file.txt", deflated.Name);
        Assert.Equal(ZipEntry.Deflated, deflated.Method);
        Assert.Equal(text.Length, deflated.Size);
        Assert.True(deflated.CompressedSize < text.Length);
        Assert.Equal(h1, deflated.LocalHeaderOffset);
        Assert.Equal(l1, ZipDirectory.LocalHeaderLength(zip.AsSpan((int)h1), deflated, checkName: true));
        var stored = entries[1];
        Assert.Equal(ZipEntry.Stored, stored.Method);
        Assert.Equal(h2, stored.LocalHeaderOffset);
        Assert.Equal(blob, zip.AsSpan((int)d2, blob.Length).ToArray());
        Assert.Equal("Assets\\text file.txt", BlockMap.NameOf(deflated.Name));
    }

    [Fact]
    public void Zip_without_an_end_record_is_refused()
    {
        var zip = new ZipWriter(true);
        zip.Add("a.txt", "a"u8.ToArray(), deflate: false);
        var bytes = zip.Finish();
        var cut = bytes[..^10];
        Assert.Throws<PackageVerificationException>(() => ZipDirectory.ReadEnd(cut, 0, cut.Length));
        Assert.Throws<PackageVerificationException>(() => ZipDirectory.ReadEnd(RandomNumberGenerator.GetBytes(4096), 0, 4096));
    }

    [Fact]
    public void Zip_with_a_file_listed_twice_is_refused()
    {
        var zip = new ZipWriter(true);
        zip.Add("same.txt", "one"u8.ToArray(), deflate: false);
        zip.Add("same.txt", "two"u8.ToArray(), deflate: false);
        var bytes = zip.Finish();
        var tailStart = 0;
        var end = ZipDirectory.ReadEnd(bytes, tailStart, bytes.Length);
        var ex = Assert.Throws<PackageVerificationException>(() => ZipDirectory.ReadEntries(bytes.AsSpan((int)end.CentralDirectoryOffset, (int)end.CentralDirectorySize), end));
        Assert.Contains("twice", ex.Message);
    }

    [Fact]
    public void Zip_whose_directory_isnt_before_its_end_records_is_refused()
    {
        var zip = new ZipWriter(false);
        zip.Add("a.txt", "abc"u8.ToArray(), deflate: false);
        var bytes = zip.Finish();
        // Point the directory one byte later.
        var eocd = bytes.Length - 22;
        bytes[eocd + 16]++;
        Assert.Throws<PackageVerificationException>(() => ZipDirectory.ReadEnd(bytes, 0, bytes.Length));
    }

    // ---- APPX digests ----

    [Fact]
    public void Appx_digests_are_parsed_by_tag()
    {
        var blob = new MemoryStream();
        blob.Write("APPX"u8);
        foreach (var tag in new[] { "AXPC", "AXCD", "AXCT", "AXBM", "AXCI" })
        {
            blob.Write(Encoding.ASCII.GetBytes(tag));
            blob.Write(SHA256.HashData(Encoding.ASCII.GetBytes(tag)));
        }
        var digests = AppxDigests.Parse(blob.ToArray());
        Assert.Equal(["AXPC", "AXCD", "AXCT", "AXBM", "AXCI"], digests.Tags);
        Assert.True(digests.Matches("AXBM", SHA256.HashData("AXBM"u8)));
        Assert.False(digests.Matches("AXBM", SHA256.HashData("AXCT"u8)));
        Assert.False(digests.Matches("AXZZ", SHA256.HashData("AXBM"u8)));
    }

    [Theory]
    [InlineData("XPPA")]
    [InlineData("short")]
    [InlineData("missing")]
    [InlineData("twice")]
    public void Malformed_appx_digests_are_refused(string damage)
    {
        var blob = new MemoryStream();
        blob.Write(damage == "XPPA" ? "XPPA"u8 : "APPX"u8);
        var tags = damage switch
        {
            "missing" => new[] { "AXPC", "AXCD", "AXCT" },
            "twice" => ["AXPC", "AXCD", "AXCT", "AXBM", "AXBM"],
            _ => ["AXPC", "AXCD", "AXCT", "AXBM"],
        };
        foreach (var tag in tags)
        {
            blob.Write(Encoding.ASCII.GetBytes(tag));
            blob.Write(new byte[32]);
        }
        var bytes = blob.ToArray();
        if (damage == "short") bytes = bytes[..^5];
        Assert.Throws<PackageVerificationException>(() => AppxDigests.Parse(bytes));
    }

    // ---- Signatures ----

    private static byte[] SignatureOf(byte[] package)
    {
        var (_, entries) = ReadZip(package);
        var p7x = entries.Single(e => e.Name == "AppxSignature.p7x");
        var header = ZipDirectory.LocalHeaderLength(package.AsSpan((int)p7x.LocalHeaderOffset), p7x, checkName: true);
        return package.AsSpan((int)(p7x.LocalHeaderOffset + header), (int)p7x.CompressedSize).ToArray();
    }

    [Fact]
    public void A_good_signature_verifies_and_gives_its_digests()
    {
        var package = TestPackages.Msix("Contoso.App", new Version(1, 0, 0, 0), TestPackages.SampleFiles(1), Signer, new() { CodeIntegrity = true });
        var digests = Signer.Verifier().Verify(SignatureOf(package), TestPackages.Publisher);
        Assert.Equal(["AXPC", "AXCD", "AXCT", "AXBM", "AXCI"], digests.Tags);
    }

    [Fact]
    public void A_signature_from_outside_microsoft_is_refused_by_the_real_verifier()
    {
        var package = TestPackages.Msix("Contoso.App", new Version(1, 0, 0, 0), TestPackages.SampleFiles(1), Signer);
        var ex = Assert.Throws<PackageVerificationException>(() => PackageSignatureVerifier.Microsoft.Verify(SignatureOf(package), TestPackages.Publisher));
        Assert.Contains("Microsoft root", ex.Message);
    }

    [Fact]
    public void A_signature_for_another_publisher_is_refused()
    {
        var package = TestPackages.Msix("Contoso.App", new Version(1, 0, 0, 0), TestPackages.SampleFiles(1), Signer);
        var ex = Assert.Throws<PackageVerificationException>(() => Signer.Verifier().Verify(SignatureOf(package), "CN=Fabrikam, O=Fabrikam, C=US"));
        Assert.Contains("not by its publisher", ex.Message);
    }

    [Fact]
    public void A_tampered_signature_is_refused()
    {
        var package = TestPackages.Msix("Contoso.App", new Version(1, 0, 0, 0), TestPackages.SampleFiles(1), Signer);
        var p7x = SignatureOf(package);
        // Somewhere in the signed content (the APPX digests sit near the start of the SignedData).
        var at = p7x.AsSpan().IndexOf("AXBM"u8) + 6;
        p7x[at] ^= 0x01;
        Assert.Throws<PackageVerificationException>(() => Signer.Verifier().Verify(p7x, TestPackages.Publisher));
    }

    [Fact]
    public void An_expired_signing_certificate_without_a_timestamp_is_refused()
    {
        using var expired = TestSigner.Create(TestPackages.Publisher, leafNotAfter: DateTimeOffset.UtcNow.AddDays(-1));
        var package = TestPackages.Msix("Contoso.App", new Version(1, 0, 0, 0), TestPackages.SampleFiles(1), expired);
        var ex = Assert.Throws<PackageVerificationException>(() => expired.Verifier().Verify(SignatureOf(package), TestPackages.Publisher));
        Assert.Contains("doesn't chain", ex.Message);
    }

    [Fact]
    public void Store_signatures_must_come_from_microsoft()
    {
        // Same structure as the Store's chain, but issued by someone else.
        using var other = TestSigner.Create(TestPackages.Publisher, organization: "Contoso Test CA", storeEku: true);
        var package = TestPackages.Msix("Contoso.App", new Version(1, 0, 0, 0), TestPackages.SampleFiles(1), other);
        var ex = Assert.Throws<PackageVerificationException>(() => other.Verifier(requireMicrosoftIssuer: true).Verify(SignatureOf(package), TestPackages.Publisher));
        Assert.Contains("not by Microsoft", ex.Message);

        using var microsoft = TestSigner.Create(TestPackages.Publisher, organization: "Microsoft Corporation", storeEku: true);
        var good = TestPackages.Msix("Contoso.App", new Version(1, 0, 0, 0), TestPackages.SampleFiles(1), microsoft);
        microsoft.Verifier(requireMicrosoftIssuer: true).Verify(SignatureOf(good), TestPackages.Publisher);

        // Without the Store's usage, only Microsoft's own packages pass.
        using var noStore = TestSigner.Create(TestPackages.Publisher, organization: "Microsoft Corporation");
        var plain = TestPackages.Msix("Contoso.App", new Version(1, 0, 0, 0), TestPackages.SampleFiles(1), noStore);
        Assert.Throws<PackageVerificationException>(() => noStore.Verifier(requireMicrosoftIssuer: true).Verify(SignatureOf(plain), TestPackages.Publisher));
    }

    [Fact]
    public void The_microsoft_roots_are_the_pinned_ones()
    {
        // Loading checks each embedded root against its pinned thumbprint.
        Assert.NotNull(PackageSignatureVerifier.Microsoft);
        Assert.Equal(2, PackageSignatureVerifier.MicrosoftRootThumbprints.Count);
    }

    // ---- Whole packages ----

    private string Save(string name, byte[] bytes)
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    private static BundlePackage Expected(byte[] package, string arch = "x64", string? resource = null) => new()
    {
        Type = resource is null ? "application" : "resource",
        Version = new Version(1, 0, 0, 0),
        Architecture = arch,
        ResourceId = resource,
        FileName = "p.msix",
        Size = package.Length,
    };

    private static readonly PackageIdentity Bundle = new("Contoso.App", TestPackages.Publisher, new Version(1, 0, 0, 0), "neutral", null);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_complete_package_verifies(bool zip64)
    {
        var package = TestPackages.Msix("Contoso.App", new Version(1, 0, 0, 0), TestPackages.SampleFiles(2), Signer, new() { Zip64 = zip64, CodeIntegrity = true });
        new BundleSlicer(verifier: Signer.Verifier()).VerifyPackage(Save("ok.msix", package), Expected(package), Bundle);
    }

    [Fact]
    public void A_resource_package_verifies_against_its_slot()
    {
        var package = TestPackages.Msix("Contoso.App", new Version(1, 0, 0, 0), TestPackages.SampleFiles(3), Signer, new() { Architecture = "neutral", ResourceId = "split.scale-125" });
        var slicer = new BundleSlicer(verifier: Signer.Verifier());
        slicer.VerifyPackage(Save("res.msix", package), Expected(package, "neutral", "split.scale-125"), Bundle);
        var ex = Assert.Throws<PackageVerificationException>(() => slicer.VerifyPackage(Save("res2.msix", package), Expected(package, "neutral", "split.scale-150"), Bundle));
        Assert.Contains("not what the bundle lists", ex.Message);
    }

    [Fact]
    public void A_flipped_byte_anywhere_fails_the_package()
    {
        var package = TestPackages.Msix("Contoso.App", new Version(1, 0, 0, 0), TestPackages.SampleFiles(4), Signer, new() { CodeIntegrity = true });
        var slicer = new BundleSlicer(verifier: Signer.Verifier());
        // Payload, block map, directory, end records: every one is covered by the signature.
        var (end, entries) = ReadZip(package);
        var payload = entries.Single(e => e.Name == "App.exe");
        var positions = new long[] { payload.LocalHeaderOffset + 100, payload.LocalHeaderOffset + 3, entries.Single(e => e.Name == "AppxBlockMap.xml").LocalHeaderOffset + 40, end.CentralDirectoryOffset + 20, package.Length - 5 };
        foreach (var position in positions)
        {
            var damaged = (byte[])package.Clone();
            damaged[position] ^= 0x20;
            var path = Save($"flip-{position}.msix", damaged);
            Assert.Throws<PackageVerificationException>(() => slicer.VerifyPackage(path, Expected(package), Bundle));
        }
    }

    [Fact]
    public void A_file_that_doesnt_match_the_signed_block_map_fails()
    {
        var package = TestPackages.Msix("Contoso.App", new Version(1, 0, 0, 0), TestPackages.SampleFiles(5), Signer, new() { WrongBlockHash = true });
        var ex = Assert.Throws<PackageVerificationException>(() => new BundleSlicer(verifier: Signer.Verifier()).VerifyPackage(Save("blocks.msix", package), Expected(package), Bundle));
        Assert.Contains("block map", ex.Message);
    }

    [Fact]
    public void A_file_the_block_map_doesnt_list_fails()
    {
        var package = TestPackages.Msix("Contoso.App", new Version(1, 0, 0, 0), TestPackages.SampleFiles(6), Signer, new() { UnlistedFile = true });
        var ex = Assert.Throws<PackageVerificationException>(() => new BundleSlicer(verifier: Signer.Verifier()).VerifyPackage(Save("extra.msix", package), Expected(package), Bundle));
        Assert.Contains("doesn't list", ex.Message);
    }

    [Fact]
    public void A_package_of_another_size_or_identity_fails()
    {
        var package = TestPackages.Msix("Contoso.Other", new Version(1, 0, 0, 0), TestPackages.SampleFiles(7), Signer);
        var slicer = new BundleSlicer(verifier: Signer.Verifier());
        var path = Save("other.msix", package);
        Assert.Contains("not what the bundle lists", Assert.Throws<PackageVerificationException>(() => slicer.VerifyPackage(path, Expected(package), Bundle)).Message);
        Assert.Contains("bytes instead of", Assert.Throws<PackageVerificationException>(() => slicer.VerifyPackage(path, Expected(package) with { Size = package.Length + 1 }, Bundle)).Message);
    }

    // ---- Block maps ----

    [Fact]
    public void Block_map_checks_every_block_and_the_size()
    {
        var data = RandomNumberGenerator.GetBytes(BlockMap.BlockSize * 2 + 10);
        var blocks = Enumerable.Range(0, 3).Select(i => SHA256.HashData(data.AsSpan(i * BlockMap.BlockSize, Math.Min(BlockMap.BlockSize, data.Length - i * BlockMap.BlockSize)))).ToList();
        var file = new BlockMapFile("a.bin", data.Length, 30, blocks);
        BlockMap.Verify(file, new MemoryStream(data));

        var flipped = (byte[])data.Clone();
        flipped[BlockMap.BlockSize + 7] ^= 1;
        Assert.Throws<PackageVerificationException>(() => BlockMap.Verify(file, new MemoryStream(flipped)));
        Assert.Throws<PackageVerificationException>(() => BlockMap.Verify(file, new MemoryStream([.. data, 0])));
        Assert.Throws<PackageVerificationException>(() => BlockMap.Verify(file, new MemoryStream(data[..^1])));
    }

    // ---- Bundle manifests and choosing parts ----

    private static BundleManifest Fixture(string name) => BundleManifest.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", name)));

    private static string[] Chosen(BundleManifest manifest, DeviceProfile device) =>
        PackageApplicability.Select(manifest, device) is { } s ? s.All.Select(p => p.FileName).ToArray() : [];

    [Fact]
    public void Bundle_manifest_lists_every_package_with_its_place()
    {
        var manifest = Fixture("todo-bundle-manifest.xml");
        Assert.Equal("Microsoft.Todos", manifest.Identity.Name);
        Assert.Equal(new Version(2, 182, 9283, 0), manifest.Identity.Version);
        Assert.StartsWith("CN=Microsoft Corporation", manifest.Identity.Publisher);
        var x64 = manifest.Packages.Single(p => p.FileName == "Todos_2.182.9283.0_x64.msix");
        Assert.True(x64.IsApplication);
        Assert.Equal("x64", x64.Architecture);
        Assert.Equal(35_263_620, x64.Offset);
        Assert.Equal(29_038_568, x64.Size);
        Assert.Equal(["en", "en-gb"], x64.Languages);
        Assert.Equal([200], x64.Scales);
        Assert.Equal(("Windows.Universal", new Version(10, 0, 17763, 0)), x64.DeviceFamilies.Single());
        var stub = manifest.Packages.First();
        Assert.True(stub.IsStub);
        Assert.Equal("arm64", stub.Architecture);
        Assert.Contains(manifest.Packages, p => p.ResourceId == "split.scale-125" && p.Scales.SequenceEqual([125]));
    }

    [Fact]
    public void An_x64_pc_at_125_percent_in_english_gets_what_windows_installs()
    {
        // What Windows installed for To Do on the test PC: x64, scale-125 and scale-150, no language packs.
        var device = new DeviceProfile("x64", [125], ["en-US"], new Version(10, 0, 26100, 0));
        Assert.Equal(["Todos_2.182.9283.0_x64.msix", "Todos_2.182.9283.0_scale-125.msix", "Todos_2.182.9283.0_scale-150.msix"], Chosen(Fixture("todo-bundle-manifest.xml"), device));
        Assert.Equal(["AppInstaller_x64.msix", "AppInstaller_scale-125.msix", "AppInstaller_scale-150.msix"], Chosen(Fixture("appinstaller-bundle-manifest.xml"), device));

        var selection = PackageApplicability.Select(Fixture("todo-bundle-manifest.xml"), device)!;
        Assert.Equal(29_038_568 + 108_152 + 122_624, selection.Size);
    }

    [Theory]
    [InlineData("arm64", "Todos_2.182.9283.0_ARM64.msix")]
    [InlineData("x86", "Todos_2.182.9283.0_x86.msix")]
    public void Each_processor_gets_its_own_build(string arch, string expected)
    {
        var chosen = Chosen(Fixture("todo-bundle-manifest.xml"), new DeviceProfile(arch, [100], ["en-US"]));
        Assert.Equal(expected, chosen[0]);
        Assert.DoesNotContain(chosen, c => c.Contains("Stub", StringComparison.Ordinal));
    }

    [Fact]
    public void An_arm_pc_without_an_arm_build_downloads_everything()
    {
        var manifest = Fixture("todo-bundle-manifest.xml");
        var noArm = manifest with { Packages = manifest.Packages.Where(p => p.Architecture != "arm64").ToList() };
        Assert.Null(PackageApplicability.Select(noArm, new DeviceProfile("arm64", [100], ["en-US"])));
    }

    [Theory]
    [InlineData("de-DE", "split.language-de")]
    [InlineData("fr-CA", "split.language-fr")]
    [InlineData("pt-BR", "split.language-pt")]
    [InlineData("zh-TW", "split.language-zh-hant")]
    [InlineData("zh-Hans-CN", "split.language-zh-hans")]
    [InlineData("sr-Latn-RS", "split.language-sr-latn")]
    [InlineData("sr-Cyrl-RS", "split.language-sr-cyrl")]
    [InlineData("nb-NO", "split.language-nb")]
    public void Languages_follow_the_windows_language_list(string language, string expected)
    {
        var selection = PackageApplicability.Select(Fixture("todo-bundle-manifest.xml"), new DeviceProfile("x64", [100], [language, "en-US"]))!;
        var languages = selection.Resources.Where(r => r.Languages.Count > 0).Select(r => r.ResourceId).ToList();
        Assert.Equal([expected], languages);
    }

    [Fact]
    public void Several_languages_get_several_packs()
    {
        var selection = PackageApplicability.Select(Fixture("appinstaller-bundle-manifest.xml"), new DeviceProfile("x64", [100], ["ca-ES-valencia", "de-AT", "en-GB"]))!;
        Assert.Equal(["split.language-ca", "split.language-de"], selection.Resources.Where(r => r.Languages.Count > 0).Select(r => r.ResourceId).Order().ToList());
    }

    [Fact]
    public void Several_displays_get_the_scales_of_each()
    {
        var selection = PackageApplicability.Select(Fixture("todo-bundle-manifest.xml"), new DeviceProfile("x64", [100, 150], ["en-US"]))!;
        Assert.Equal(["split.scale-100", "split.scale-125", "split.scale-150"], selection.Resources.Select(r => r.ResourceId).ToList());
    }

    [Fact]
    public void Unknown_displays_get_every_scale()
    {
        var selection = PackageApplicability.Select(Fixture("todo-bundle-manifest.xml"), new DeviceProfile("x64", [], ["en-US"]))!;
        Assert.Equal(["split.scale-100", "split.scale-125", "split.scale-150", "split.scale-400"], selection.Resources.Select(r => r.ResourceId).ToList());
    }

    [Theory]
    [InlineData(100, new[] { 100, 125 })]
    [InlineData(125, new[] { 125, 150 })]
    [InlineData(150, new[] { 150, 200 })]
    [InlineData(175, new[] { 150, 200 })]
    [InlineData(300, new[] { 200, 400 })]
    [InlineData(450, new[] { 400 })]
    public void Scales_are_the_display_and_the_next_one_up(int display, int[] expected)
    {
        Assert.Equal(expected, PackageApplicability.WantedScales([display], [100, 125, 150, 200, 400]).Order().ToArray());
    }

    [Fact]
    public void Qualifiers_dan_store_doesnt_choose_by_leave_the_choice_to_windows()
    {
        var manifest = Fixture("todo-bundle-manifest.xml");
        var dx = manifest with
        {
            Packages = [.. manifest.Packages, new BundlePackage { Type = "resource", Version = new Version(1, 0), Architecture = "neutral", FileName = "dx.msix", OtherQualifiers = ["DXFeatureLevel=dx11"] }],
        };
        Assert.Null(PackageApplicability.Select(dx, new DeviceProfile("x64", [100], ["en-US"])));
    }

    [Fact]
    public void Packages_for_a_newer_windows_are_skipped()
    {
        var device = new DeviceProfile("x64", [100], ["en-US"], new Version(10, 0, 17134, 0));
        // Every To Do package needs 17763; on older Windows nothing fits.
        Assert.Null(PackageApplicability.Select(Fixture("todo-bundle-manifest.xml"), device));
    }

    [Theory]
    [InlineData("en-US", "en", true)]
    [InlineData("en", "en-gb", true)]
    [InlineData("de-DE", "en", false)]
    [InlineData("zh-CN", "zh-hant", false)]
    [InlineData("zh-HK", "zh-tw", true)]
    [InlineData("sr-Latn-RS", "sr-cyrl-ba", false)]
    [InlineData("bs", "bs-latn-ba", true)]
    public void Language_matching(string user, string package, bool matches)
    {
        Assert.Equal(matches, PackageApplicability.LanguageMatches(user, package));
    }

    [Fact]
    public void Bundle_manifest_with_a_doctype_is_refused()
    {
        var xml = """<?xml version="1.0"?><!DOCTYPE Bundle [<!ENTITY x "y">]><Bundle><Identity Name="a" Publisher="CN=a" Version="1.0.0.0"/></Bundle>""";
        Assert.Throws<PackageVerificationException>(() => BundleManifest.Parse(Encoding.UTF8.GetBytes(xml)));
    }
}
