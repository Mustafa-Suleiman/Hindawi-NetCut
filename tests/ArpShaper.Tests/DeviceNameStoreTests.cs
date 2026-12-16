using System.Net.NetworkInformation;
using ArpShaper;
using Xunit;

namespace ArpShaper.Tests;

public class DeviceNameStoreTests
{
    [Fact]
    public void SavedNameRoundTripsByMac()
    {
        string path = TempPath();
        try
        {
            var store = new DeviceNameStore(path);
            var mac = PhysicalAddress.Parse("AA-BB-CC-DD-EE-FF");

            Assert.True(store.Set(mac, "Living room TV"));
            Assert.Equal("Living room TV", store.Get(mac));

            var reloaded = new DeviceNameStore(path);
            Assert.Equal("Living room TV", reloaded.Get(mac));
        }
        finally
        {
            Delete(path);
        }
    }

    [Fact]
    public void NamesAreTrimmedAndCapped()
    {
        string path = TempPath();
        try
        {
            var store = new DeviceNameStore(path);
            var mac = PhysicalAddress.Parse("AA-BB-CC-DD-EE-FF");

            Assert.True(store.Set(mac, "  Living   room\ttv  "));
            Assert.Equal("Living room tv", store.Get(mac));

            Assert.True(store.Set(mac, new string('x', 100)));
            Assert.Equal(64, store.Get(mac)!.Length);
        }
        finally
        {
            Delete(path);
        }
    }

    [Fact]
    public void EmptyNameRemovesTheOverride()
    {
        string path = TempPath();
        try
        {
            var store = new DeviceNameStore(path);
            var mac = PhysicalAddress.Parse("AA-BB-CC-DD-EE-FF");

            store.Set(mac, "TV");
            Assert.True(store.Set(mac, "   "));
            Assert.Null(store.Get(mac));
            Assert.Equal(0, new DeviceNameStore(path).Count);
        }
        finally
        {
            Delete(path);
        }
    }

    [Fact]
    public void BrokenFileLoadsAsEmpty()
    {
        string path = TempPath();
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "{ definitely not json");

            var store = new DeviceNameStore(path);
            Assert.Equal(0, store.Count);
            Assert.Null(store.Get(PhysicalAddress.Parse("AA-BB-CC-DD-EE-FF")));
        }
        finally
        {
            Delete(path);
        }
    }

    [Fact]
    public void MacKeysAreNormalized()
    {
        string path = TempPath();
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, """{"aa-bb-cc-dd-ee-ff":"Desk"}""");

            var store = new DeviceNameStore(path);
            Assert.Equal("Desk", store.Get(PhysicalAddress.Parse("AA-BB-CC-DD-EE-FF")));
        }
        finally
        {
            Delete(path);
        }
    }

    private static string TempPath() =>
        Path.Combine(Path.GetTempPath(), "arpshaper-tests", Guid.NewGuid().ToString("N") + ".json");

    private static void Delete(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
            string? directory = Path.GetDirectoryName(path);
            if (directory is not null && Directory.Exists(directory) &&
                !Directory.EnumerateFileSystemEntries(directory).Any())
                Directory.Delete(directory);
        }
        catch
        {
            // Test cleanup only.
        }
    }
}
