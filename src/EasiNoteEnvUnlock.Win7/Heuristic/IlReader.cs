using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;

namespace EasiNoteEnvUnlock.Win7
{
    internal sealed class IlReader
    {
        private static readonly Dictionary<ushort, OpCode> OpCodeMap = BuildMap();

        private static Dictionary<ushort, OpCode> BuildMap()
        {
            var map = new Dictionary<ushort, OpCode>();
            foreach (FieldInfo field in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                if (field.FieldType != typeof(OpCode)) continue;
                var op = (OpCode)field.GetValue(null);
                map[unchecked((ushort)op.Value)] = op;
            }
            return map;
        }

        public static int GetHeaderOffset(byte[] image, uint rva, MetadataImage metadata)
        {
            return metadata.RvaToOffset(rva, 1);
        }

        public static void Decode(byte[] image, int headerOffset, MetadataImage metadata, MethodEvidence evidence)
        {
            int first = image[headerOffset];
            int codeOffset;
            int codeSize;
            if ((first & 3) == 2)
            {
                codeSize = first >> 2;
                codeOffset = headerOffset + 1;
                evidence.Reason = "tiny";
            }
            else if ((first & 3) == 3)
            {
                int flags = image[headerOffset] | (image[headerOffset + 1] << 8);
                int headerDwords = (flags >> 12) & 0x0F;
                if (headerDwords < 3) throw new MetadataFormatException("Invalid fat IL header.");
                codeSize = image[headerOffset + 4] | (image[headerOffset + 5] << 8) | (image[headerOffset + 6] << 16) | (image[headerOffset + 7] << 24);
                codeOffset = headerOffset + headerDwords * 4;
                evidence.Reason = "fat";
            }
            else
            {
                throw new MetadataFormatException("Unsupported IL header format.");
            }
            if (codeSize < 0 || codeOffset < 0 || codeOffset + codeSize > image.Length)
                throw new MetadataFormatException("IL body extends outside file.");
            evidence.HeaderFileOffset = headerOffset;
            evidence.IlLength = codeSize;
            int pos = codeOffset;
            int end = codeOffset + codeSize;
            while (pos < end)
            {
                int offset = pos;
                byte firstByte = image[pos++];
                ushort key = firstByte;
                if (firstByte == 0xFE)
                {
                    if (pos >= end) break;
                    key = (ushort)(0xFE00 | image[pos++]);
                }
                OpCode op;
                if (!OpCodeMap.TryGetValue(key, out op))
                    throw new MetadataFormatException("Unknown IL opcode at offset " + offset + ".");
                long intOperand = 0;
                uint token = 0;
                string stringOperand = null;
                bool hasInt = false;
                switch (op.OperandType)
                {
                    case OperandType.InlineNone:
                        break;
                    case OperandType.ShortInlineI:
                        if (pos >= end) throw new MetadataFormatException("Truncated IL operand.");
                        intOperand = unchecked((sbyte)image[pos++]);
                        hasInt = true;
                        break;
                    case OperandType.InlineI:
                        if (pos + 4 > end) throw new MetadataFormatException("Truncated IL operand.");
                        intOperand = (int)(image[pos] | (image[pos + 1] << 8) | (image[pos + 2] << 16) | (image[pos + 3] << 24));
                        pos += 4;
                        hasInt = true;
                        break;
                    case OperandType.InlineI8:
                    case OperandType.InlineR:
                        pos += 8;
                        break;
                    case OperandType.ShortInlineR:
                        pos += 4;
                        break;
                    case OperandType.ShortInlineVar:
                        pos += 1;
                        break;
                    case OperandType.InlineVar:
                        pos += 2;
                        break;
                    case OperandType.ShortInlineBrTarget:
                        pos += 1;
                        break;
                    case OperandType.InlineBrTarget:
                        pos += 4;
                        break;
                    case OperandType.InlineSwitch:
                        if (pos + 4 > end) throw new MetadataFormatException("Truncated IL switch.");
                        int count = image[pos] | (image[pos + 1] << 8) | (image[pos + 2] << 16) | (image[pos + 3] << 24);
                        pos += 4;
                        if (count < 0 || (long)pos + (long)count * 4 > end) throw new MetadataFormatException("Invalid IL switch.");
                        pos += count * 4;
                        break;
                    case OperandType.InlineString:
                    case OperandType.InlineMethod:
                    case OperandType.InlineField:
                    case OperandType.InlineType:
                    case OperandType.InlineTok:
                    case OperandType.InlineSig:
                        if (pos + 4 > end) throw new MetadataFormatException("Truncated IL token.");
                        token = (uint)(image[pos] | (image[pos + 1] << 8) | (image[pos + 2] << 16) | (image[pos + 3] << 24));
                        pos += 4;
                        if (op.OperandType == OperandType.InlineString)
                            stringOperand = metadata.ResolveUserString(token);
                        break;
                    default:
                        throw new MetadataFormatException("Unsupported IL operand type " + op.OperandType + ".");
                }
                if (pos > end) throw new MetadataFormatException("Truncated IL instruction.");

                if (hasInt) evidence.IntConstants.Add((int)intOperand);
                // Numeric short forms ldc.i4.m1 .. ldc.i4.8.
                if (key >= 0x15 && key <= 0x1E)
                    evidence.IntConstants.Add((int)key - 0x16);
                if (!string.IsNullOrEmpty(stringOperand))
                    evidence.UserStrings.Add(stringOperand);
                if (op.OperandType == OperandType.InlineMethod)
                {
                    string target = metadata.ResolveMethodToken(token);
                    if (!string.IsNullOrEmpty(target)) evidence.Calls.Add(target);
                }
            }
        }
    }
}
