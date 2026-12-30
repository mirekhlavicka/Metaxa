using System.Runtime.InteropServices;
using System.Text;
using System.Xml.Linq;

namespace Metaxa.Meshing.Tests;

/// <summary>Reads the arrays of a .vtu file with inline base64 data.</summary>
public sealed class VtuFile(byte[] data)
{
    private readonly XElement _piece = XDocument.Parse(Encoding.UTF8.GetString(data)).Descendants("Piece").Single();

    public int Points => (int)_piece.Attribute("NumberOfPoints")!;
    public int Cells => (int)_piece.Attribute("NumberOfCells")!;

    public double[] Doubles(string name) => MemoryMarshal.Cast<byte, double>(Array(name, "Float64")).ToArray();
    public int[] Ints(string name) => MemoryMarshal.Cast<byte, int>(Array(name, "Int32")).ToArray();
    public byte[] Bytes(string name) => Array(name, "UInt8");

    private byte[] Array(string name, string type)
    {
        var array = _piece.Descendants("DataArray").Single(a => (string?)a.Attribute("Name") == name);
        Assert.Equal(type, (string?)array.Attribute("type"));
        var block = Convert.FromBase64String(array.Value.Trim());
        Assert.Equal((ulong)block.Length - 8, BitConverter.ToUInt64(block));
        return block[8..];
    }
}
