using System.Security.Cryptography;
using RunAllThreads;

var directory = Directory.CreateTempSubdirectory("RunAllThreads-tests-");
try
{
    var original = Enumerable.Range(0, 256).Select(index => (byte)index).ToArray();
    var expectedHash = SHA256.HashData(original);
    var expectedPreview = Convert.ToHexString(original.AsSpan(0, 64));
    int reads = 0;
    using var snapshot = ByteSnapshot.Capture((uint)original.Length, index =>
    {
        reads++;
        return original[index];
    });
    Array.Clear(original);

    var path = Path.Combine(directory.FullName, "snapshot.bin");
    File.WriteAllBytes(path, new byte[512]);
    snapshot.Save(path);
    snapshot.Save(path);
    var exported = File.ReadAllBytes(path);

    Require(exported.Length == original.Length, "Saved byte length changed.");
    Require(SHA256.HashData(exported).SequenceEqual(expectedHash), "Saved byte hash changed.");
    Require(reads == original.Length, "Saving accessed the original data again.");
    Require(snapshot.PreviewIsTruncated && snapshot.PreviewHex == expectedPreview, "Hex preview changed.");

    using var empty = ByteSnapshot.Capture(0, _ => throw new InvalidOperationException("Empty input was read."));
    empty.Save(path);
    Require(new FileInfo(path).Length == 0 && empty.PreviewHex.Length == 0 && !empty.PreviewIsTruncated,
        "An empty array did not round-trip.");

    Console.WriteLine($"Byte snapshot length, preview, SHA-256, repeated save, and empty-array checks passed. {Convert.ToHexString(expectedHash)}");
}
finally
{
    directory.Delete(recursive: true);
}

static void Require(bool condition, string message)
{
    if (!condition)
        throw new InvalidOperationException(message);
}
