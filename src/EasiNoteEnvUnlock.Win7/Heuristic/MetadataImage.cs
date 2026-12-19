using System;
using System.Collections.Generic;
using System.Text;

namespace EasiNoteEnvUnlock.Win7
{
    internal sealed class MetadataFormatException : Exception
    {
        public MetadataFormatException(string message) : base(message) { }
    }

    internal sealed class MethodRow
    {
        public int Rid;
        public uint Rva;
        public ushort ImplFlags;
        public ushort Flags;
        public string Name;
        public uint SignatureIndex;
        public bool ReturnsBoolean;
    }

    /// <summary>
    /// Read-only ECMA-335 metadata reader for the handful of tables needed by
    /// heuristic discovery. It never loads or executes the inspected assembly
    /// and uses only APIs present in .NET Framework 4.5 / Windows 7.
    /// </summary>
    internal sealed class MetadataImage
    {
        private readonly byte[] image;
        private readonly List<MethodRow> methods = new List<MethodRow>();
        private readonly string[] memberRefNames;
        private readonly byte[] usHeap;
        private readonly byte[] blobHeap;
        private readonly int stringsOffset;
        private readonly int stringsSize;

        public List<MethodRow> Methods { get { return methods; } }

        public MetadataImage(byte[] bytes)
        {
            image = bytes;
            int pe = ReadI32(0x3C);
            if (image.Length < 0x40 || image[0] != (byte)'M' || image[1] != (byte)'Z' || pe < 0 || pe > image.Length - 24)
                throw new MetadataFormatException("Invalid DOS/PE header.");
            if (!(image[pe] == (byte)'P' && image[pe + 1] == (byte)'E' && image[pe + 2] == 0 && image[pe + 3] == 0))
                throw new MetadataFormatException("Missing PE signature.");
            if (ReadU16(pe + 4) != 0x014C)
                throw new MetadataFormatException("Only x86/AnyCPU PE32 IL images are supported.");
            int optional = pe + 24;
            if (optional > image.Length - 2 || ReadU16(optional) != 0x010B)
                throw new MetadataFormatException("Only PE32 IL assemblies are supported.");
            int clrDir = optional + 96 + 14 * 8;
            uint clrRva = ReadU32(clrDir);
            if (clrRva == 0)
                throw new MetadataFormatException("No CLI header (not a managed assembly).");
            int clr = RvaToOffset(clrRva, 72);
            int clrFlags = ReadI32(clr + 16);
            if ((clrFlags & 0x1) == 0)
                throw new MetadataFormatException("Assembly is not marked IL-only.");
            uint metadataRva = ReadU32(clr + 8);
            int metadata = RvaToOffset(metadataRva, 16);
            if (ReadU32(metadata) != 0x424A5342)
                throw new MetadataFormatException("Invalid metadata signature.");

            int versionLength = ReadI32(metadata + 12);
            if (versionLength < 0 || versionLength > 256)
                throw new MetadataFormatException("Invalid metadata version length.");
            int streamPos = metadata + 16 + versionLength;
            int streamCount = ReadU16(streamPos + 2);
            streamPos += 4;
            int tablesOffset = -1;
            int usOffset = -1, usSize = 0;
            int blobOffset = -1, blobSize = 0;
            stringsOffset = -1;
            stringsSize = 0;
            for (int i = 0; i < streamCount; i++)
            {
                int relative = ReadI32(streamPos);
                int size = ReadI32(streamPos + 4);
                int nameStart = streamPos + 8;
                var name = new StringBuilder();
                while (nameStart + name.Length < image.Length && name.Length < 32)
                {
                    byte c = image[nameStart + name.Length];
                    if (c == 0) break;
                    name.Append((char)c);
                }
                string streamName = name.ToString();
                if (relative < 0 || size < 0 || metadata + relative > image.Length || metadata + relative + size > image.Length)
                    throw new MetadataFormatException("Metadata stream lies outside file.");
                switch (streamName)
                {
                    case "#~":
                    case "#-":
                        tablesOffset = metadata + relative;
                        break;
                    case "#Strings":
                        stringsOffset = metadata + relative;
                        stringsSize = size;
                        break;
                    case "#US":
                        usOffset = metadata + relative;
                        usSize = size;
                        break;
                    case "#Blob":
                        blobOffset = metadata + relative;
                        blobSize = size;
                        break;
                }
                streamPos = nameStart + ((name.Length + 1 + 3) & ~3);
            }
            if (tablesOffset < 0 || stringsOffset < 0 || blobOffset < 0)
                throw new MetadataFormatException("Required metadata streams are missing.");
            usHeap = usOffset < 0 ? new byte[0] : Slice(usOffset, usSize);
            blobHeap = Slice(blobOffset, blobSize);

            byte heapSizes = image[tablesOffset + 6];
            int stringWidth = (heapSizes & 0x01) != 0 ? 4 : 2;
            int guidWidth = (heapSizes & 0x02) != 0 ? 4 : 2;
            int blobWidth = (heapSizes & 0x04) != 0 ? 4 : 2;
            ulong valid = ReadU64(tablesOffset + 8);
            var rows = new int[64];
            int rowCountPos = tablesOffset + 24;
            for (int t = 0; t < 64; t++)
            {
                if ((valid & (1UL << t)) == 0) continue;
                rows[t] = ReadI32(rowCountPos);
                rowCountPos += 4;
                if (rows[t] < 0)
                    throw new MetadataFormatException("Negative metadata row count.");
                if (t > 44 && rows[t] > 0)
                    throw new MetadataFormatException("Unexpected metadata table " + t + ".");
            }

            Func<int, int> indexWidth = t => rows[t] < 65536 ? 2 : 4;
            int typeDefOrRef = CodedWidth(2, rows[2], rows[1], rows[27]);
            int resolutionScope = CodedWidth(2, rows[0], rows[26], rows[35], rows[1]);
            int memberRefParent = CodedWidth(3, rows[2], rows[1], rows[26], rows[6], rows[27]);
            int[] sizes = new int[11];
            sizes[0] = 2 + stringWidth + 3 * guidWidth;
            sizes[1] = resolutionScope + 2 * stringWidth;
            sizes[2] = 4 + 2 * stringWidth + typeDefOrRef + indexWidth(4) + indexWidth(6);
            sizes[3] = indexWidth(4);
            sizes[4] = 2 + stringWidth + blobWidth;
            sizes[5] = indexWidth(6);
            sizes[6] = 4 + 2 + 2 + stringWidth + blobWidth + indexWidth(8);
            sizes[7] = indexWidth(8);
            sizes[8] = 2 + 2 + stringWidth;
            sizes[9] = indexWidth(2) + typeDefOrRef;
            sizes[10] = memberRefParent + stringWidth + blobWidth;

            int offset = rowCountPos;
            memberRefNames = new string[rows[10] + 1];
            for (int t = 0; t <= 10; t++)
            {
                if (rows[t] > 0 && ((long)offset + (long)rows[t] * sizes[t] > image.Length || offset < 0))
                    throw new MetadataFormatException("Metadata table extends outside file.");
                if (t == 6)
                {
                    int at = offset;
                    for (int rid = 1; rid <= rows[6]; rid++)
                    {
                        var m = new MethodRow();
                        m.Rid = rid;
                        m.Rva = ReadU32(at);
                        m.ImplFlags = ReadU16(at + 4);
                        m.Flags = ReadU16(at + 6);
                        m.Name = ReadString(ReadIndex(at + 8, stringWidth));
                        m.SignatureIndex = (uint)ReadIndex(at + 8 + stringWidth, blobWidth);
                        m.ReturnsBoolean = MethodReturnsBoolean(m.SignatureIndex);
                        methods.Add(m);
                        at += sizes[t];
                    }
                }
                else if (t == 10)
                {
                    int at = offset;
                    for (int rid = 1; rid <= rows[10]; rid++)
                    {
                        int namePos = at + memberRefParent;
                        memberRefNames[rid] = ReadString(ReadIndex(namePos, stringWidth));
                        at += sizes[t];
                    }
                }
                offset += rows[t] * sizes[t];
            }
        }

        private static int CodedWidth(int tagBits, params int[] rowCounts)
        {
            int max = 0;
            for (int i = 0; i < rowCounts.Length; i++)
                if (rowCounts[i] > max) max = rowCounts[i];
            return max < (1 << (16 - tagBits)) ? 2 : 4;
        }

        public int RvaToOffset(uint rva, int needed)
        {
            int pe = ReadI32(0x3C);
            ushort sectionCount = ReadU16(pe + 6);
            int optional = pe + 24;
            ushort optionalSize = ReadU16(pe + 20);
            int sections = optional + optionalSize;
            for (int i = 0; i < sectionCount; i++)
            {
                int s = sections + i * 40;
                if (s + 40 > image.Length) break;
                uint virtualSize = ReadU32(s + 8);
                uint virtualAddress = ReadU32(s + 12);
                uint rawSize = ReadU32(s + 16);
                uint rawPointer = ReadU32(s + 20);
                uint mapped = Math.Max(virtualSize, rawSize);
                if (rva < virtualAddress || rva - virtualAddress >= mapped) continue;
                uint delta = rva - virtualAddress;
                if (delta + (uint)needed > rawSize) break;
                long result = (long)rawPointer + delta;
                if (result < 0 || result + needed > image.Length) break;
                return (int)result;
            }
            throw new MetadataFormatException("RVA 0x" + rva.ToString("X") + " cannot be mapped to file data.");
        }

        public string ResolveMethodToken(uint token)
        {
            int table = (int)(token >> 24);
            int rid = (int)(token & 0x00FFFFFF);
            if (rid <= 0) return null;
            if (table == 0x06 && rid <= methods.Count) return methods[rid - 1].Name;
            if (table == 0x0A && rid < memberRefNames.Length) return memberRefNames[rid];
            return null;
        }

        public string ResolveUserString(uint token)
        {
            if ((token >> 24) != 0x70) return null;
            int offset = (int)(token & 0x00FFFFFF);
            if (offset <= 0 || offset >= usHeap.Length) return null;
            int header;
            int length = ReadCompressedUnsigned(usHeap, offset, out header);
            int start = offset + header;
            if (length <= 0 || header <= 0 || start + length > usHeap.Length) return null;
            int charBytes = length - 1;
            if (charBytes <= 0) return string.Empty;
            if ((charBytes & 1) != 0) charBytes--;
            return Encoding.Unicode.GetString(usHeap, start, charBytes);
        }

        private bool MethodReturnsBoolean(uint signatureIndex)
        {
            if (signatureIndex == 0 || signatureIndex >= blobHeap.Length) return false;
            int header;
            int length = ReadCompressedUnsigned(blobHeap, (int)signatureIndex, out header);
            int pos = (int)signatureIndex + header;
            if (length <= 0 || header <= 0 || pos + length > blobHeap.Length) return false;
            byte callingConvention = blobHeap[pos++];
            int ignored;
            if ((callingConvention & 0x10) != 0)
            {
                ReadCompressedUnsigned(blobHeap, pos, out ignored);
                pos += ignored;
            }
            ReadCompressedUnsigned(blobHeap, pos, out ignored);
            pos += ignored;
            if (pos >= blobHeap.Length) return false;
            return blobHeap[pos] == 0x02;
        }

        private static int ReadCompressedUnsigned(byte[] heap, int offset, out int consumed)
        {
            if (offset < 0 || offset >= heap.Length) { consumed = 0; return 0; }
            int b = heap[offset];
            if ((b & 0x80) == 0) { consumed = 1; return b; }
            if ((b & 0xC0) == 0x80)
            {
                if (offset + 1 >= heap.Length) { consumed = 0; return 0; }
                consumed = 2; return ((b & 0x3F) << 8) | heap[offset + 1];
            }
            if ((b & 0xE0) == 0xC0)
            {
                if (offset + 3 >= heap.Length) { consumed = 0; return 0; }
                consumed = 4;
                return ((b & 0x1F) << 24) | (heap[offset + 1] << 16) | (heap[offset + 2] << 8) | heap[offset + 3];
            }
            consumed = 0;
            return 0;
        }

        private string ReadString(int index)
        {
            if (index <= 0 || index >= stringsSize) return string.Empty;
            int start = stringsOffset + index;
            int end = start;
            int limit = Math.Min(image.Length, stringsOffset + stringsSize);
            while (end < limit && image[end] != 0) end++;
            return Encoding.UTF8.GetString(image, start, end - start);
        }

        private byte[] Slice(int offset, int length)
        {
            var result = new byte[length];
            Buffer.BlockCopy(image, offset, result, 0, length);
            return result;
        }

        private int ReadIndex(int offset, int width)
        {
            return width == 4 ? (int)ReadU32(offset) : ReadU16(offset);
        }

        private ushort ReadU16(int offset)
        {
            if (offset < 0 || offset + 2 > image.Length) throw new MetadataFormatException("Unexpected end of metadata.");
            return (ushort)(image[offset] | (image[offset + 1] << 8));
        }

        private uint ReadU32(int offset)
        {
            if (offset < 0 || offset + 4 > image.Length) throw new MetadataFormatException("Unexpected end of metadata.");
            return (uint)(image[offset] | (image[offset + 1] << 8) | (image[offset + 2] << 16) | (image[offset + 3] << 24));
        }

        private int ReadI32(int offset)
        {
            return unchecked((int)ReadU32(offset));
        }

        private ulong ReadU64(int offset)
        {
            if (offset < 0 || offset + 8 > image.Length) throw new MetadataFormatException("Unexpected end of metadata.");
            return (ulong)ReadU32(offset) | ((ulong)ReadU32(offset + 4) << 32);
        }
    }
}
