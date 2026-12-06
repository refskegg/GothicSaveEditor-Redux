namespace GSE.Core.ZenGin;

public static class ZenGinArchiveConstants
{
    public const byte TypeString   = 0x01;
    public const byte TypeInt      = 0x02;
    public const byte TypeFloat    = 0x03;
    public const byte TypeByte     = 0x04;
    public const byte TypeWord     = 0x05;
    public const byte TypeBool     = 0x06;
    public const byte TypeVec3     = 0x07;
    public const byte TypeColor    = 0x08;
    public const byte TypeRaw      = 0x09;
    public const byte TypeRawFloat = 0x0A;
    public const byte TypeEnum10   = 0x10;
    public const byte TypeEnum11   = 0x11;
    public const byte TypeHash     = 0x12;

    public const int LogStatusNone     = 0;
    public const int LogStatusRunning  = 1;
    public const int LogStatusSuccess  = 2;
    public const int LogStatusFailed   = 3;
    public const int LogStatusObsolete = 4;
}
