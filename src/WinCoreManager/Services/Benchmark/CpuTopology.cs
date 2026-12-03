using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace WinCoreManager.Services.Benchmark;

public readonly record struct LogicalProcessor(ushort Group, byte Number);

/// <summary>Um núcleo físico: classe de eficiência (maior = mais rápido em CPUs híbridas) e seus processadores lógicos.</summary>
public sealed record PhysicalCore(byte EfficiencyClass, bool Smt, IReadOnlyList<LogicalProcessor> Processors);

/// <summary>
/// Topologia por GetLogicalProcessorInformationEx(RelationProcessorCore). Port de <c>topology()</c>/<c>_pin()</c>/<c>_full_speed()</c>
/// de stellarhub/engine/benchmark.py (StellarHub 3.0.0, GPL-3.0), estendido para mais de 64 processadores lógicos:
/// a afinidade usa SetThreadGroupAffinity com o grupo real em vez de uma máscara de 64 bits.
/// </summary>
public static partial class CpuTopology
{
    private const int RelationProcessorCore = 0;
    private const byte LtpPcSmt = 1;

    public static IReadOnlyList<PhysicalCore> Read()
    {
        try
        {
            uint size = 0;
            GetLogicalProcessorInformationEx(RelationProcessorCore, IntPtr.Zero, ref size);
            if (size > 0)
            {
                var buffer = Marshal.AllocHGlobal((int)size);
                try
                {
                    if (GetLogicalProcessorInformationEx(RelationProcessorCore, buffer, ref size))
                    {
                        var bytes = new byte[size];
                        Marshal.Copy(buffer, bytes, 0, (int)size);
                        var cores = Parse(bytes);
                        if (cores.Count > 0) return cores;
                    }
                }
                finally { Marshal.FreeHGlobal(buffer); }
            }
        }
        catch (Exception e) when (e is EntryPointNotFoundException or DllNotFoundException) { }
        return Enumerable.Range(0, Environment.ProcessorCount)
            .Select(i => new PhysicalCore(0, false, [new LogicalProcessor((ushort)(i / 64), (byte)(i % 64))])).ToArray();
    }

    /// <summary>Lê o buffer SYSTEM_LOGICAL_PROCESSOR_INFORMATION_EX (layout x64/x86 idêntico para esta relação).</summary>
    internal static IReadOnlyList<PhysicalCore> Parse(ReadOnlySpan<byte> raw)
    {
        var cores = new List<PhysicalCore>();
        var offset = 0;
        while (offset + 8 <= raw.Length)
        {
            var relation = BinaryPrimitives.ReadInt32LittleEndian(raw[offset..]);
            var entrySize = BinaryPrimitives.ReadInt32LittleEndian(raw[(offset + 4)..]);
            if (entrySize <= 0 || offset + entrySize > raw.Length) break;
            if (relation == RelationProcessorCore && entrySize >= 48)
            {
                var flags = raw[offset + 8];
                var efficiency = raw[offset + 9];
                var groupCount = BinaryPrimitives.ReadUInt16LittleEndian(raw[(offset + 30)..]);
                var processors = new List<LogicalProcessor>();
                for (var g = 0; g < groupCount; g++)
                {
                    var at = offset + 32 + g * 16;
                    if (at + 10 > offset + entrySize) break;
                    var mask = BinaryPrimitives.ReadUInt64LittleEndian(raw[at..]);
                    var group = BinaryPrimitives.ReadUInt16LittleEndian(raw[(at + 8)..]);
                    for (var bit = 0; bit < 64; bit++)
                        if ((mask >> bit & 1) != 0) processors.Add(new(group, (byte)bit));
                }
                if (processors.Count > 0) cores.Add(new(efficiency, (flags & LtpPcSmt) != 0 || processors.Count > 1, processors));
            }
            offset += entrySize;
        }
        return cores;
    }

    /// <summary>Fixa a thread atual em um processador lógico e a retira do EcoQoS (só esta thread; nada global muda).</summary>
    public static void PinCurrentThread(LogicalProcessor? processor)
    {
        FullSpeed();
        if (processor is not { } lp) return;
        var affinity = new GroupAffinity { Mask = (UIntPtr)(1UL << lp.Number), Group = lp.Group };
        SetThreadGroupAffinity(GetCurrentThread(), ref affinity, out _);
    }

    /// <summary>
    /// O Windows rebaixa threads de processos com a janela oculta (núcleos E, clock baixo), o que faria o resultado depender
    /// da janela estar visível. Desativa o throttling só para a thread chamadora.
    /// </summary>
    public static void FullSpeed()
    {
        var state = new PowerThrottlingState { Version = 1, ControlMask = 1, StateMask = 0 };
        try { SetThreadInformation(GetCurrentThread(), 3, ref state, (uint)Marshal.SizeOf<PowerThrottlingState>()); }
        catch (EntryPointNotFoundException) { }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct GroupAffinity
    {
        public UIntPtr Mask;
        public ushort Group;
        public ushort Reserved0, Reserved1, Reserved2;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PowerThrottlingState { public uint Version, ControlMask, StateMask; }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetLogicalProcessorInformationEx(int relationship, IntPtr buffer, ref uint length);

    [LibraryImport("kernel32.dll")]
    private static partial IntPtr GetCurrentThread();

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetThreadGroupAffinity(IntPtr thread, ref GroupAffinity affinity, out GroupAffinity previous);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetThreadInformation(IntPtr thread, int informationClass, ref PowerThrottlingState information, uint size);
}
