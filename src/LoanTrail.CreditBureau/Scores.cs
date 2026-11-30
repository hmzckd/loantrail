using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace LoanTrail.CreditBureau;

public static class Scores
{
    public static int For(string nationalId)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(nationalId));
        return 1 + (int)(BinaryPrimitives.ReadUInt32BigEndian(hash) % 1900);
    }
}
