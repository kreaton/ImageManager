using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace MetaFileIndexer.Core;

/// <summary>What kind of drive a folder is on, and how many files to read at once there.</summary>
public sealed record DriveDescription(string Description, bool? IsSolidState, string? Bus, int RecommendedParallelism)
{
    public override string ToString() => Description;
}

/// <summary>
/// Asks Windows whether the drive under a folder has a seek penalty (a spinning disk) and which bus it is on.
/// Metadata reads are small (a file's header), so a scan is bound by latency rather than throughput, and
/// several reads in flight pay off even on a USB spinning disk, whose command queue reorders them:
/// measured on a 5 TB USB HDD, 1 → 30, 4 → 52, 8 → 64-77 and 16 → 59 files a second.
/// </summary>
public static class DriveProbe
{
    public static DriveDescription Describe(string folder)
    {
        var processors = Math.Max(1, Environment.ProcessorCount);
        var ssdParallelism = Math.Clamp(processors, 4, 8);
        string root;
        try
        {
            root = Path.GetPathRoot(Path.GetFullPath(folder)) ?? "";
        }
        catch (Exception)
        {
            return new("Unknown drive", null, null, 4);
        }

        if (root.StartsWith(@"\\", StringComparison.Ordinal))
            return new("Network share", null, "Network", 4);

        DriveType type;
        try
        {
            type = new DriveInfo(root).DriveType;
        }
        catch (Exception)
        {
            type = DriveType.Unknown;
        }
        if (type == DriveType.Network)
            return new("Network drive", null, "Network", 4);
        if (type == DriveType.CDRom)
            return new("Optical drive", false, null, 1);

        if (!OperatingSystem.IsWindows() || root.Length < 2 || root[1] != ':')
            return new("Unknown drive", null, null, 4);

        var (seekPenalty, bus, product) = Query(@"\\.\" + root[..2]);
        var busName = bus switch
        {
            7 => "USB",
            17 => "NVMe",
            11 => "SATA",
            10 => "SAS",
            3 => "ATA",
            8 => "RAID",
            12 => "SD",
            13 => "MMC",
            14 => "Virtual",
            15 => "Virtual",
            null => null,
            _ => $"bus {bus}",
        };
        var media = seekPenalty switch { true => "HDD", false => "SSD", null => "Disk" };
        var description = string.Join(" ", new[] { media, busName is null ? null : $"on {busName}", product is null ? null : $"({product})" }
            .Where(part => part is not null));

        var parallelism = seekPenalty switch
        {
            true => 4,
            false => ssdParallelism,
            // USB enclosures often don't answer the seek-penalty query.
            null => type == DriveType.Removable ? 4 : 8,
        };
        return new(description, seekPenalty is null ? null : !seekPenalty, busName, parallelism);
    }

    private const uint IoctlStorageQueryProperty = 0x002D1400;
    private const int StorageDeviceProperty = 0;
    private const int StorageDeviceSeekPenaltyProperty = 7;

    private static (bool? SeekPenalty, int? Bus, string? Product) Query(string volume)
    {
        try
        {
            // No access rights needed for these queries, so no elevation either.
            using var handle = CreateFile(volume, 0, FileShare.ReadWrite, IntPtr.Zero, FileMode.Open, 0, IntPtr.Zero);
            if (handle.IsInvalid)
                return (null, null, null);

            bool? seekPenalty = null;
            var penalty = new byte[12];
            if (QueryProperty(handle, StorageDeviceSeekPenaltyProperty, penalty))
                seekPenalty = penalty[8] != 0;

            int? bus = null;
            string? product = null;
            var device = new byte[1024];
            if (QueryProperty(handle, StorageDeviceProperty, device))
            {
                bus = BitConverter.ToInt32(device, 28);
                var productOffset = BitConverter.ToInt32(device, 16);
                if (productOffset > 0 && productOffset < device.Length)
                {
                    var end = Array.IndexOf(device, (byte)0, productOffset);
                    var text = System.Text.Encoding.ASCII.GetString(device, productOffset, (end < 0 ? device.Length : end) - productOffset).Trim();
                    product = text.Length > 0 ? text : null;
                }
            }
            return (seekPenalty, bus, product);
        }
        catch (Exception)
        {
            return (null, null, null);
        }
    }

    private static bool QueryProperty(SafeFileHandle handle, int propertyId, byte[] output)
    {
        // STORAGE_PROPERTY_QUERY: PropertyId, QueryType (0 = standard), AdditionalParameters[1].
        var query = new byte[12];
        BitConverter.GetBytes(propertyId).CopyTo(query, 0);
        return DeviceIoControl(handle, IoctlStorageQueryProperty, query, query.Length, output, output.Length, out _, IntPtr.Zero);
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string fileName, uint desiredAccess, FileShare shareMode,
        IntPtr securityAttributes, FileMode creationDisposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(SafeFileHandle device, uint ioControlCode, byte[] inBuffer, int inBufferSize,
        byte[] outBuffer, int outBufferSize, out int bytesReturned, IntPtr overlapped);
}
