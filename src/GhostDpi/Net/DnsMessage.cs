using System;
using System.Collections.Generic;
using System.Net;
using System.Text;

namespace GhostDpi
{
    internal sealed class DnsRecord
    {
        public DnsRecord(string name, ushort type, IPAddress address, string target)
        {
            Name = name;
            Type = type;
            Address = address;
            Target = target;
        }

        public string Name { get; }
        public ushort Type { get; }

        /// <summary>For A/AAAA records.</summary>
        public IPAddress Address { get; }

        /// <summary>For CNAME records.</summary>
        public string Target { get; }
    }

    internal sealed class DnsResponse
    {
        public ushort Id;
        public bool IsResponse;
        public bool Truncated;
        public int ResponseCode;
        public string QuestionName;
        public readonly List<DnsRecord> Answers = new List<DnsRecord>();
    }

    /// <summary>Minimal RFC 1035 message encoding/decoding (queries and A/AAAA/CNAME answers).</summary>
    internal static class DnsMessage
    {
        public const ushort TypeA = 1;
        public const ushort TypeCname = 5;
        public const ushort TypeAaaa = 28;
        private const int MaxPointerJumps = 32;

        public static byte[] BuildQuery(ushort id, string name, ushort type = TypeA)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                throw new ArgumentException("Alan adı boş olamaz.", nameof(name));
            }
            var bytes = new List<byte>
            {
                (byte)(id >> 8), (byte)id,
                0x01, 0x00, // standard query, recursion desired
                0x00, 0x01, // one question
                0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
            };
            foreach (var label in name.TrimEnd('.').Split('.'))
            {
                var encoded = Encoding.ASCII.GetBytes(label);
                if (encoded.Length == 0 || encoded.Length > 63)
                {
                    throw new ArgumentException("Geçersiz alan adı: " + name, nameof(name));
                }
                bytes.Add((byte)encoded.Length);
                bytes.AddRange(encoded);
            }
            bytes.Add(0);
            bytes.Add((byte)(type >> 8));
            bytes.Add((byte)type);
            bytes.Add(0x00);
            bytes.Add(0x01); // class IN
            return bytes.ToArray();
        }

        /// <exception cref="FormatException">The message is malformed or truncated.</exception>
        public static DnsResponse Parse(byte[] data)
        {
            if (data == null || data.Length < 12)
            {
                throw new FormatException("DNS mesajı çok kısa");
            }
            var response = new DnsResponse
            {
                Id = ReadUInt16(data, 0),
                IsResponse = (data[2] & 0x80) != 0,
                Truncated = (data[2] & 0x02) != 0,
                ResponseCode = data[3] & 0x0F,
            };
            int questions = ReadUInt16(data, 4);
            int answers = ReadUInt16(data, 6);
            var offset = 12;
            for (var i = 0; i < questions; i++)
            {
                var name = ReadName(data, ref offset);
                if (i == 0)
                {
                    response.QuestionName = name;
                }
                Require(data, offset, 4);
                offset += 4;
            }
            for (var i = 0; i < answers; i++)
            {
                var name = ReadName(data, ref offset);
                Require(data, offset, 10);
                var type = ReadUInt16(data, offset);
                int length = ReadUInt16(data, offset + 8);
                offset += 10;
                Require(data, offset, length);
                IPAddress address = null;
                string target = null;
                if (type == TypeA && length == 4)
                {
                    address = new IPAddress(Slice(data, offset, 4));
                }
                else if (type == TypeAaaa && length == 16)
                {
                    address = new IPAddress(Slice(data, offset, 16));
                }
                else if (type == TypeCname)
                {
                    var targetOffset = offset;
                    target = ReadName(data, ref targetOffset);
                }
                response.Answers.Add(new DnsRecord(name, type, address, target));
                offset += length;
            }
            return response;
        }

        private static string ReadName(byte[] data, ref int offset)
        {
            var labels = new List<string>();
            var position = offset;
            var jumped = false;
            var jumps = 0;
            while (true)
            {
                Require(data, position, 1);
                var length = data[position];
                if (length == 0)
                {
                    position++;
                    break;
                }
                if ((length & 0xC0) == 0xC0)
                {
                    Require(data, position, 2);
                    if (++jumps > MaxPointerJumps)
                    {
                        throw new FormatException("DNS adında döngü");
                    }
                    var pointer = ((length & 0x3F) << 8) | data[position + 1];
                    if (!jumped)
                    {
                        offset = position + 2;
                    }
                    jumped = true;
                    position = pointer;
                    continue;
                }
                if ((length & 0xC0) != 0)
                {
                    throw new FormatException("Desteklenmeyen DNS etiketi");
                }
                Require(data, position + 1, length);
                labels.Add(Encoding.ASCII.GetString(data, position + 1, length));
                position += 1 + length;
            }
            if (!jumped)
            {
                offset = position;
            }
            return string.Join(".", labels);
        }

        private static ushort ReadUInt16(byte[] data, int offset)
        {
            Require(data, offset, 2);
            return (ushort)((data[offset] << 8) | data[offset + 1]);
        }

        private static byte[] Slice(byte[] data, int offset, int length)
        {
            var result = new byte[length];
            Buffer.BlockCopy(data, offset, result, 0, length);
            return result;
        }

        private static void Require(byte[] data, int offset, int length)
        {
            if (offset < 0 || length < 0 || offset + length > data.Length)
            {
                throw new FormatException("DNS mesajı kesik");
            }
        }
    }
}
