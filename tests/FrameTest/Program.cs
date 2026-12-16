using System.Net;
using System.Net.NetworkInformation;
using ArpShaper;

// Wire-format check for the ARP frames, no NIC required.
var dst = PhysicalAddress.Parse("FF-FF-FF-FF-FF-FF");
var src = PhysicalAddress.Parse("00-11-22-33-44-55");
var zero = PhysicalAddress.Parse("00-00-00-00-00-00");

string request = Convert.ToHexString(Lan.BuildArp(dst, src, IPAddress.Parse("192.168.1.10"), zero, IPAddress.Parse("192.168.1.1"), reply: false));
string expected = "FFFFFFFFFFFF" + "001122334455" + "0806" + "0001" + "0800" + "06" + "04" + "0001"
                + "001122334455" + "C0A8010A" + "000000000000" + "C0A80101";

Console.WriteLine($"request : {request}");
Console.WriteLine($"expected: {expected}");
if (request != expected)
{
    Console.WriteLine("FAIL: request frame mismatch");
    return 1;
}

string reply = Convert.ToHexString(Lan.BuildArp(src, dst, IPAddress.Parse("192.168.1.1"), src, IPAddress.Parse("192.168.1.10"), reply: true));
Console.WriteLine($"reply   : {reply}");
if (reply.Substring(40, 4) != "0002")
{
    Console.WriteLine("FAIL: reply opcode not at offset 20");
    return 1;
}

Console.WriteLine($"length   : {Lan.BuildArp(dst, src, IPAddress.Parse("192.168.1.10"), zero, IPAddress.Parse("192.168.1.1"), false).Length} bytes");
Console.WriteLine("OK");
return 0;
