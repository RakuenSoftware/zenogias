// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using Xeno.Disc;

namespace Xeno.Tests.Domain;

/// <summary>The original signed count loops return before offsets for nonpositive counts, without hiding later slots.</summary>
internal static class FieldSpritePageContracts
{
    public static void Native(string image,string file)
    {
        using var disc=XenoDisc.OpenImage(image);using var json=JsonDocument.Parse(File.ReadAllBytes(file));int checks=0,fields=0;
        static string Hash(ushort[] words)
        {
            var bytes=new byte[words.Length*2];for(int i=0;i<words.Length;i++)BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(i*2),words[i]);
            return Convert.ToHexStringLower(SHA256.HashData(bytes));
        }
        foreach(var row in json.RootElement.EnumerateArray())
        {
            int field=row.GetProperty("field").GetInt32();var archive=FieldArchive.Load(disc,field);var vram=new PsxVram();Array.Fill(vram.Words,(ushort)0xcdcd);
            void Check(bool ok,string reason){if(!ok)throw new Exception($"Field{field}: {reason}");checks++;}
            Check(Hash(vram.Words)==row.GetProperty("vram_before").GetString(),"Initial native VRAM differs.");
            int call=0;var expected=row.GetProperty("calls");
            vram.Written+=(x,y,w,h)=>
            {
                Check(call<expected.GetArrayLength(),"Extra native upload.");var next=expected[call++];var rect=next.GetProperty("rect");
                Check(x==rect[0].GetInt32() && y==rect[1].GetInt32() && w==rect[2].GetInt32() && h==rect[3].GetInt32(),"Upload rectangle differs.");
                Check(Hash(vram.Read(x,y,w,h))==next.GetProperty("payload_sha256").GetString(),"Upload payload differs.");
            };
            int uploads=FieldVram.UploadSpritePages(vram,archive.Raw,archive.SpritePages);
            Check(uploads==row.GetProperty("uploads").GetInt32() && call==expected.GetArrayLength(),"Upload count differs.");
            Check(Hash(vram.Words)==row.GetProperty("vram_after").GetString(),"Final native VRAM differs.");fields++;
        }
        Console.WriteLine($"FIELD_SPRITE_PAGE_NATIVE_PASS fields={fields} checks={checks} original_rectangles_payloads_vram=true");
    }

    public static void Run()
    {
        int checks=0;
        void Check(bool ok,string reason){if(!ok)throw new Exception(reason);checks++;}
        static void I(byte[] b,int at,int value)=>BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(at),value);
        var vram=new PsxVram();Array.Fill(vram.Words,(ushort)0x4567);int writes=0;vram.Written+=(_,_,_,_)=>writes++;
        foreach(int count in new[]{0,-1,int.MinValue})
        {
            var outer=new byte[4];I(outer,0,count);
            Check(FieldVram.UploadSpritePages(vram,[],outer)==0,"Nonpositive outer count read an absent offset/placement.");
        }
        var archive=new byte[24]; // Three placement rows at x0/y0, x1/y0, x2/y0.
        BinaryPrimitives.WriteUInt16LittleEndian(archive.AsSpan(8),1);
        BinaryPrimitives.WriteUInt16LittleEndian(archive.AsSpan(16),2);
        var pages=new byte[38];I(pages,0,3);I(pages,4,16);I(pages,8,20);I(pages,12,34);
        I(pages,16,unchecked((int)0xe111111e)); // Actual authored entry word seen in original164/165.
        I(pages,20,1);I(pages,24,8);BinaryPrimitives.WriteUInt16LittleEndian(pages.AsSpan(28),1);BinaryPrimitives.WriteUInt16LittleEndian(pages.AsSpan(30),1);BinaryPrimitives.WriteUInt16LittleEndian(pages.AsSpan(32),0x1234);I(pages,34,0);
        Check(FieldVram.UploadSpritePages(vram,archive,pages)==1,"Negative first entry hid a later positive slot.");
        Check(writes==1 && vram[1,0]==0x1234 && vram[0,0]==0x4567 && vram[2,0]==0x4567,"Signed-empty entries changed VRAM or valid later upload was lost.");
        void Reject(byte[] b,string reason)
        {
            try{FieldVram.UploadSpritePages(new PsxVram(),archive,b);throw new Exception(reason);}catch(InvalidDataException){checks++;}
        }
        var bad=(byte[])pages.Clone();I(bad,16,int.MaxValue);Reject(bad,"Positive picture count escaped table bounds.");
        bad=(byte[])pages.Clone();I(bad,0,int.MaxValue);Reject(bad,"Positive outer count overflowed table bounds.");
        bad=(byte[])pages.Clone();I(bad,4,int.MaxValue);Reject(bad,"Entry offset overflowed bounds.");
        bad=(byte[])pages.Clone();I(bad,24,int.MaxValue);Reject(bad,"Picture-relative offset overflowed bounds.");
        bad=(byte[])pages.Clone();BinaryPrimitives.WriteUInt16LittleEndian(bad.AsSpan(28),1024);Reject(bad,"Positive upload escaped VRAM/data bounds.");
        Check(vram.Words.Count(word=>word!=0x4567)==1,"Signed-count handling wrote extra pixels.");
        Console.WriteLine($"FIELD_SPRITE_PAGE_CONTRACTS_PASS checks={checks}");
    }
}
