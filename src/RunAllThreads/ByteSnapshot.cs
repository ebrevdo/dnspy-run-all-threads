using System.IO;

namespace RunAllThreads;

public sealed class ByteSnapshot : IDisposable
{
    private const int PreviewLimit = 64;
    private readonly FileStream data;

    public uint Length { get; }
    public string PreviewHex { get; }
    public bool PreviewIsTruncated => Length > PreviewLimit;

    private ByteSnapshot(FileStream data, uint length, string previewHex)
    {
        this.data = data;
        Length = length;
        PreviewHex = previewHex;
    }

    internal static ByteSnapshot Capture(uint length, Func<uint, byte> readByte)
    {
        var path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        var data = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None,
            bufferSize: 4096, options: FileOptions.DeleteOnClose);
        try
        {
            var preview = new byte[Math.Min(length, PreviewLimit)];
            for (uint index = 0; index < length; index++)
            {
                byte value = readByte(index);
                data.WriteByte(value);
                if (index < preview.Length)
                    preview[index] = value;
            }

            return new ByteSnapshot(data, length, Convert.ToHexString(preview));
        }
        catch
        {
            data.Dispose();
            throw;
        }
    }

    public void Save(string path)
    {
        var destination = Path.GetFullPath(path);
        var temporaryPath = Path.Combine(Path.GetDirectoryName(destination)!, Path.GetRandomFileName());
        var temporaryFile = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            using (temporaryFile)
            {
                lock (data)
                {
                    data.Position = 0;
                    data.CopyTo(temporaryFile);
                }
            }

            File.Move(temporaryPath, destination, overwrite: true);
        }
        finally
        {
            File.Delete(temporaryPath);
        }
    }

    public void Dispose()
    {
        lock (data)
            data.Dispose();
    }
}
