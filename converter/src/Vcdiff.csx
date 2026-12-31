using System;
using System.IO;

public static class Vcdiff
{
    private const int Add = 1;
    private const int Run = 2;
    private const int Copy = 3;
    private const int BlockSize = 32;
    private const int TableBits = 22;
    private const int WindowSize = 1 << 23;

    private struct Step
    {
        public int Type;
        public int Size;
        public int Mode;
    }

    private static readonly Step[,] Instructions = BuildInstructions();

    public static bool IsPatch(byte[] data)
    {
        return data.Length > 4 && data[0] == 0xD6 && data[1] == 0xC3 && data[2] == 0xC4;
    }

    public static byte[] Apply(byte[] source, byte[] patch)
    {
        int at = 4;
        if (!IsPatch(patch) || patch[3] != 0)
        {
            throw new InvalidDataException();
        }

        int header = patch[at++];
        if ((header & 1) != 0)
        {
            throw new NotSupportedException();
        }
        if ((header & 2) != 0)
        {
            throw new InvalidDataException();
        }
        if ((header & 4) != 0)
        {
            int length = (int)ReadNumber(patch, ref at);
            at += length;
        }

        var result = new MemoryStream(source.Length);
        while (at < patch.Length)
        {
            result.Write(ReadWindow(source, patch, result, ref at));
        }
        return result.ToArray();
    }

    public static byte[] Create(byte[] source, byte[] target)
    {
        var table = new int[1 << TableBits];
        Array.Fill(table, -1);
        for (int i = 0; i + BlockSize <= source.Length; i += 16)
        {
            table[Hash(source, i)] = i;
        }

        var output = new MemoryStream();
        output.Write(new byte[] { 0xD6, 0xC3, 0xC4, 0, 0 });
        for (int start = 0; start < target.Length; start += WindowSize)
        {
            WriteWindow(output, source, target, table, start, Math.Min(target.Length, start + WindowSize));
        }
        return output.ToArray();
    }

    private static Step[,] BuildInstructions()
    {
        var table = new Step[256, 2];
        int row = 0;

        void Put(int type, int size, int mode, int type2 = 0, int size2 = 0, int mode2 = 0)
        {
            table[row, 0] = new Step { Type = type, Size = size, Mode = mode };
            table[row, 1] = new Step { Type = type2, Size = size2, Mode = mode2 };
            row++;
        }

        Put(Run, 0, 0);
        for (int size = 0; size <= 17; size++)
        {
            Put(Add, size, 0);
        }
        for (int mode = 0; mode < 9; mode++)
        {
            Put(Copy, 0, mode);
            for (int size = 4; size <= 18; size++)
            {
                Put(Copy, size, mode);
            }
        }
        for (int mode = 0; mode < 9; mode++)
        {
            for (int size = 1; size <= 4; size++)
            {
                for (int copy = 4; copy <= (mode < 6 ? 6 : 4); copy++)
                {
                    Put(Add, size, 0, Copy, copy, mode);
                }
            }
        }
        for (int mode = 0; mode < 9; mode++)
        {
            Put(Copy, 4, mode, Add, 1, 0);
        }
        return table;
    }

    private static byte[] ReadWindow(byte[] source, byte[] patch, MemoryStream written, ref int at)
    {
        int flags = patch[at++];
        long segmentSize = 0;
        long segmentStart = 0;
        byte[] segment = source;
        if ((flags & 3) != 0)
        {
            segmentSize = ReadNumber(patch, ref at);
            segmentStart = ReadNumber(patch, ref at);
            if ((flags & 2) != 0)
            {
                segment = written.ToArray();
            }
            if (segmentStart < 0 || segmentSize < 0 || segmentStart + segmentSize > segment.Length)
            {
                throw new InvalidDataException();
            }
        }

        ReadNumber(patch, ref at);
        var output = new byte[checked((int)ReadNumber(patch, ref at))];
        if (patch[at++] != 0)
        {
            throw new NotSupportedException();
        }

        int dataSize = (int)ReadNumber(patch, ref at);
        int codeSize = (int)ReadNumber(patch, ref at);
        int addressSize = (int)ReadNumber(patch, ref at);
        uint checksum = 0;
        if ((flags & 4) != 0)
        {
            checksum = (uint)(patch[at] << 24 | patch[at + 1] << 16 | patch[at + 2] << 8 | patch[at + 3]);
            at += 4;
        }

        int data = at;
        int code = data + dataSize;
        int codeEnd = code + codeSize;
        int address = codeEnd;
        at = codeEnd + addressSize;
        if (at > patch.Length)
        {
            throw new InvalidDataException();
        }

        var near = new long[4];
        var same = new long[768];
        int nextNear = 0;
        int position = 0;
        while (code < codeEnd)
        {
            int opcode = patch[code++];
            for (int i = 0; i < 2; i++)
            {
                Step step = Instructions[opcode, i];
                if (step.Type == 0)
                {
                    continue;
                }

                int size = step.Size == 0 ? (int)ReadNumber(patch, ref code) : step.Size;
                if (size > output.Length - position)
                {
                    throw new InvalidDataException();
                }
                if (step.Type == Add)
                {
                    Buffer.BlockCopy(patch, data, output, position, size);
                    data += size;
                    position += size;
                    continue;
                }
                if (step.Type == Run)
                {
                    Array.Fill(output, patch[data++], position, size);
                    position += size;
                    continue;
                }

                long here = segmentSize + position;
                long from;
                if (step.Mode == 0)
                {
                    from = ReadNumber(patch, ref address);
                }
                else if (step.Mode == 1)
                {
                    from = here - ReadNumber(patch, ref address);
                }
                else if (step.Mode < 6)
                {
                    from = near[step.Mode - 2] + ReadNumber(patch, ref address);
                }
                else
                {
                    from = same[(step.Mode - 6) * 256 + patch[address++]];
                }
                if (from < 0 || from >= here)
                {
                    throw new InvalidDataException();
                }

                near[nextNear] = from;
                nextNear = (nextNear + 1) % near.Length;
                same[from % same.Length] = from;
                for (; size > 0 && from < segmentSize; size--)
                {
                    output[position++] = segment[segmentStart + from++];
                }
                for (int own = (int)(from - segmentSize); size > 0; size--)
                {
                    output[position++] = output[own++];
                }
            }
        }

        if (position != output.Length || ((flags & 4) != 0 && Adler32(output) != checksum))
        {
            throw new InvalidDataException();
        }
        return output;
    }

    private static void WriteWindow(MemoryStream output, byte[] source, byte[] target, int[] table, int start, int end)
    {
        var data = new MemoryStream();
        var code = new MemoryStream();
        var addresses = new MemoryStream();
        int pending = start;

        void Flush(int until)
        {
            if (until > pending)
            {
                code.WriteByte(1);
                WriteNumber(code, until - pending);
                data.Write(target, pending, until - pending);
            }
        }

        int at = start;
        while (at < end)
        {
            int length = 0;
            int match = at + BlockSize <= end ? table[Hash(target, at)] : -1;
            if (match >= 0)
            {
                length = target.AsSpan(at, end - at).CommonPrefixLength(source.AsSpan(match));
            }
            if (length < BlockSize)
            {
                at++;
                continue;
            }

            int back = 0;
            while (at - back > pending && match - back > 0 && target[at - back - 1] == source[match - back - 1])
            {
                back++;
            }
            Flush(at - back);
            code.WriteByte(19);
            WriteNumber(code, length + back);
            WriteNumber(addresses, match - back);
            at += length;
            pending = at;
        }
        Flush(end);

        var body = new MemoryStream();
        WriteNumber(body, end - start);
        body.WriteByte(0);
        WriteNumber(body, data.Length);
        WriteNumber(body, code.Length);
        WriteNumber(body, addresses.Length);
        data.WriteTo(body);
        code.WriteTo(body);
        addresses.WriteTo(body);

        output.WriteByte(1);
        WriteNumber(output, source.Length);
        WriteNumber(output, 0);
        WriteNumber(output, body.Length);
        body.WriteTo(output);
    }

    private static long ReadNumber(byte[] data, ref int at)
    {
        long value = 0;
        for (int i = 0; i < 10; i++)
        {
            int next = data[at++];
            value = (value << 7) | (long)(next & 127);
            if (next < 128)
            {
                return value;
            }
        }
        throw new InvalidDataException();
    }

    private static void WriteNumber(Stream stream, long value)
    {
        var bytes = new byte[10];
        int at = bytes.Length;
        bytes[--at] = (byte)(value & 127);
        while ((value >>= 7) > 0)
        {
            bytes[--at] = (byte)(value & 127 | 128);
        }
        stream.Write(bytes, at, bytes.Length - at);
    }

    private static int Hash(byte[] data, int at)
    {
        ulong hash = 0;
        for (int i = 0; i < BlockSize; i += 8)
        {
            hash = (hash ^ BitConverter.ToUInt64(data, at + i)) * 0x9E3779B97F4A7C15UL;
            hash ^= hash >> 29;
        }
        return (int)(hash >> (64 - TableBits));
    }

    private static uint Adler32(byte[] data)
    {
        uint a = 1;
        uint b = 0;
        foreach (byte value in data)
        {
            a = (a + value) % 65521;
            b = (b + a) % 65521;
        }
        return (b << 16) | a;
    }
}
