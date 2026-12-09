using System.Runtime.InteropServices;

namespace WayType;

// A second instance would register its own GlobalShortcuts handle for the same shortcut id, so every
// press would toggle dictation twice and net to nothing. Only the process holding this lock may run.
internal sealed class SingleInstanceLock : IDisposable
{
    // Linux libc constants: O_RDWR=2, O_CREAT=64, LOCK_EX=2, LOCK_NB=4.
    private const int OpenReadWrite = 2;
    private const int OpenCreate = 64;
    private const int LockExclusive = 2;
    private const int LockNonBlocking = 4;
    private const uint LockFileMode = 0x1A4;

    private int _fileDescriptor = -1;

    private SingleInstanceLock(int fileDescriptor)
    {
        _fileDescriptor = fileDescriptor;
    }

    public static SingleInstanceLock? TryAcquire(string lockFilePath)
    {
        var directory = Path.GetDirectoryName(lockFilePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        int descriptor = Native.open(lockFilePath, OpenReadWrite | OpenCreate, LockFileMode);
        if (descriptor < 0)
        {
            return null;
        }

        if (Native.flock(descriptor, LockExclusive | LockNonBlocking) != 0)
        {
            Native.close(descriptor);
            return null;
        }

        return new SingleInstanceLock(descriptor);
    }

    public void Dispose()
    {
        if (_fileDescriptor >= 0)
        {
            Native.close(_fileDescriptor);
            _fileDescriptor = -1;
        }
    }

    private static class Native
    {
        [DllImport("libc")]
        public static extern int open([MarshalAs(UnmanagedType.LPUTF8Str)] string pathname, int flags, uint mode);

        [DllImport("libc")]
        public static extern int flock(int fd, int operation);

        [DllImport("libc")]
        public static extern int close(int fd);
    }
}