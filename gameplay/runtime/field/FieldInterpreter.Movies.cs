// SPDX-License-Identifier: AGPL-3.0-only
namespace Xeno.Field;

/// <summary>
/// Movie opcodes: each writes the field movie words (<see cref="IFieldHost.Movie"/>, 800c3a20.. / 800adb70..) as the
/// retail handler in its comment does; the field movie loop (<see cref="FieldMovieLoop"/>) plays the request. In the fe
/// table the retail handler sees the PC on the second byte, so its operand offsets and advances are one less than here.
/// </summary>
public sealed partial class FieldInterpreter
{
    private void RegisterMovies()
    {
        Register(0x160, static vm => vm.PlayMovie());                                                              // 8008ec30
        Register(0x1a0, static vm => vm.PlayMovieRange());                                                         // 8008ea58
        Register(0x167, static vm => vm.TextureMovie());                                                           // 8008ee14
        Register(0x161, static vm =>                                                                               // 8008e9f8
        {
            var movie = vm.Host.Movie;
            if (movie.Started != 0) { movie.Started = 0; vm.Advance(2); }                                         // 8008ea38
            vm.Yielded = true;
        });
        Register(0x185, static vm => { vm.Set(vm.U16(2), vm.Host.Movie.Frame); vm.Advance(4); });                  // 8008a2a0
        Register(0x1cb, static vm => { vm.Host.Movie.StopRequests++; vm.Yielded = true; vm.Advance(2); });         // 800a0eb0
        Register(0x1cc, static vm => { if (vm.Host.Movie.State == 0) vm.Advance(2); vm.Yielded = true; });         // 800a0e54
    }

    /// <summary>
    /// fe 60 (8008ec30, 10 bytes): waits for the running field (800adbdc); file, sector, last frame and mode through
    /// 800acdec. First frame 1, 320x256; mode bits 0xc0 go to 800adb80, the low nibble selects the buffers: 0 at x 320
    /// with actor 0's scripts running (800adb74 = 1), 1 at 0 (16-bit), 2 at 0 (24-bit). No cue list, no loop; requests
    /// the movie and ends the frame.
    /// </summary>
    private void PlayMovie()
    {
        if (!Host.FieldRunning) { Yielded = true; return; }                                                         // 8008ec44
        var movie = Host.Movie;
        movie.File = (short)ImmediateOrVariable(2); movie.Sector = (ushort)ImmediateOrVariable(4); movie.LastFrame = (short)ImmediateOrVariable(6);
        int mode = ImmediateOrVariable(8);
        movie.Flags = mode & 0xc0; movie.Width = 0x140; movie.Height = 0x100; movie.Mode = (short)(mode & 0xf); movie.FirstFrame = 1;
        switch (mode & 0xf)
        {
            case 0: movie.X0 = 0x140; movie.Y0 = 0; movie.X1 = 0x140; movie.Y1 = 0x100; movie.State = 1; movie.Depth24 = 0; break;   // 8008ed28
            case 1: movie.X0 = movie.Y0 = movie.X1 = 0; movie.Y1 = 0x100; movie.State = 0; movie.Depth24 = 0; break;                // 8008ed60
            case 2: movie.X0 = movie.Y0 = movie.X1 = 0; movie.Y1 = 0x100; movie.State = 0; movie.Depth24 = 1; break;                // 8008ed98
        }
        movie.CueList = 0xff; movie.Loop = 0; movie.Request = 1;
        Yielded = true; Advance(10);
    }

    /// <summary>
    /// fe a0 (8008ea58, 13 bytes): waits for the running field; file, sector, first and last frame and the cue list as
    /// signed literals or variables by the flags byte at +12 (0x80..0x08). Full screen 320x256 at 0 (24-bit), XA audio
    /// on (800adb80 = 0x40), the mode's low nibble kept; requests the movie and ends the frame.
    /// </summary>
    private void PlayMovieRange()
    {
        if (!Host.FieldRunning) { Yielded = true; return; }                                                         // 8008ea6c
        var movie = Host.Movie; int flags = U8(12);
        movie.File = (short)Operand(2, flags, 0x80); movie.Sector = (ushort)Operand(4, flags, 0x40);
        movie.FirstFrame = (short)Operand(6, flags, 0x20); movie.LastFrame = (short)Operand(8, flags, 0x10);
        movie.CueList = (short)Operand(10, flags, 0x08);
        movie.Width = 0x140; movie.Flags = 0x40; movie.Depth24 = 1; movie.Height = 0x100;
        movie.X1 = movie.Y0 = movie.X0 = 0; movie.Y1 = 0x100; movie.Loop = 0; movie.Mode &= 0xf;
        movie.State = 0; movie.Request = 1;
        Yielded = true; Advance(13);
    }

    /// <summary>
    /// fe 67 (8008ee14, 20 bytes): nine 800acdec operands: file, sector, first, last, mode (0xfe loops; bit 0x40 to
    /// 800adb80; the low nibble kept), VRAM x and y of both buffers, width, height. The movie plays into VRAM while the
    /// field runs (800adb74 = 2), 16-bit, no cue list; requested without ending the frame.
    /// </summary>
    private void TextureMovie()
    {
        var movie = Host.Movie;
        movie.File = (short)ImmediateOrVariable(2); movie.Sector = (ushort)ImmediateOrVariable(4);
        movie.FirstFrame = (short)ImmediateOrVariable(6); movie.LastFrame = (short)ImmediateOrVariable(8);
        int mode = ImmediateOrVariable(10) & 0xffff;
        movie.Loop = (short)(mode == 0xfe ? 1 : 0);
        movie.X0 = movie.X1 = (short)ImmediateOrVariable(12); movie.Y0 = movie.Y1 = (short)ImmediateOrVariable(14);
        movie.Width = (short)ImmediateOrVariable(16); movie.Height = (short)ImmediateOrVariable(18);
        movie.Flags = mode & 0x40; movie.CueList = 0xff; movie.State = 2; movie.Depth24 = 0; movie.Mode = (short)(mode & 0xf);
        movie.Request = 1;
        Advance(20);
    }
}
