// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using Xeno.Disc;

namespace Xeno.Tests.Domain;

internal static class SpriteSheetWrapContracts
{
    public static void Run(string? actualBank=null)
    {
        int checks=0;
        void Check(bool ok,string reason){if(!ok)throw new Exception(reason);checks++;}
        var bytes=new byte[132];
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(0),3);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(4),16);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(8),20);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(12),96);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(20),0x8001);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(22),6);
        bytes[26]=1;BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(30),20);
        bytes[40]=2;bytes[43]=4;bytes[44]=1;
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(96),1);
        var bank=new SpriteBank(bytes);var vram=new PsxVram();
        vram.Write(0,0,1,1,new ushort[]{0x2222});vram.Write(320,0,1,1,new ushort[]{0x3333});vram.Write(258,480,2,1,new ushort[]{0x001f,0x03e0});
        var sheet=new SpriteSheet(vram,(960,0),null,(256,480));
        var wrapped=bank.Frame(1,sheet);
        Check(wrapped.Reads.Contains((0,0,1,1)),"Null-table page1 did not wrap to the native VRAM page0.");
        Check(wrapped.Pieces[0].Image.Pixels[0]==255 && wrapped.Pieces[0].Image.Pixels[1]==0,"Wrapped piece sampled the wrong texels/palette.");
        var redirected=bank.Frame(1,sheet with{Pages=new Dictionary<int,(int,int)>{{1,(320,0)}}});
        Check(redirected.Reads.Contains((320,0,1,1)),"Installed actor page table did not replace the default origin.");
        Check(redirected.Pieces[0].Image.Pixels[0]==0 && redirected.Pieces[0].Image.Pixels[1]==255,"Actor-table redraw retained stale wrapped pixels.");
        try{bank.Frame(1,sheet with{Pages=new Dictionary<int,(int,int)>()});throw new Exception("Missing installed page table entry was silently accepted.");}
        catch(InvalidDataException e)when(e.Message.Contains("no entry")){checks++;}
        bytes[40]=0;
        var origin=bank.Frame(1,sheet with{Pages=new Dictionary<int,(int,int)>()});
        Check(origin.Reads.Contains((960,0,1,1)),"Page zero stopped using its owning origin.");
        if(actualBank!=null)
        {
            byte[] original=File.ReadAllBytes(actualBank);
            Check(Convert.ToHexStringLower(SHA256.HashData(original))=="7c02bddc900a1323046e89ccdfdf0a886935ffae68e949ce8a0ec05c58f64cb1","Original180 bank fixture identity changed.");
            var actual=new SpriteBank(original);Check(actual.FrameCount==80 && actual.SheetPictures,"Actual bank format changed.");
            var realSheet=new SpriteSheet(vram,(960,0),null,(256,480));
            for(int frame=1;frame<=actual.FrameCount;frame++)
            {
                var before=actual.Frame(frame,realSheet);
                var after=actual.Frame(frame,realSheet with{Pages=new Dictionary<int,(int,int)>{{1,(320,256)},{2,(384,256)}}});
                Check(before.Pieces.Count==after.Pieces.Count,"Page installation changed the source piece count.");
                Check(before.Reads.All(r=>r.X>=0 && r.X+r.Width<=1024),"A wrapped picture read beyond native VRAM.");
            }
            Check(actual.Frame(1,realSheet).Reads.Any(r=>r.X<64 && r.Y==157),"Actual first overflowing piece did not read wrapped page0.");
            Console.WriteLine("SPRITE_SHEET_WRAP_ACTUAL_PASS frames=80 origin=960,0 actor_table=320,256;384,256 fixture=original180member2");
        }
        Console.WriteLine($"SPRITE_SHEET_WRAP_PASS checks={checks} native_vram_wrap=true later_actor_table=true strict_missing_entry=true");
    }
    public static void Native(string file)
    {
        using var json=JsonDocument.Parse(File.ReadAllBytes(file));int cases=0,checks=0,pixels=0;
        var vram=new PsxVram();for(int i=0;i<vram.Words.Length;i++)vram.Words[i]=(ushort)(0x8000|((i*73+(i>>10)*19)&0x7fff));
        foreach(var row in json.RootElement.GetProperty("cases").EnumerateArray())
        {
            string name=row.GetProperty("name").GetString()!;
            void Check(bool ok,string why){if(!ok)throw new Exception($"{name}: {why}");checks++;}
            var bank=new SpriteBank(Convert.FromHexString(row.GetProperty("bankCodeHex").GetString()!));
            var xy=row.GetProperty("origin");var origin=(X:xy[0].GetInt32(),Y:xy[1].GetInt32());
            var cp=row.GetProperty("clut");var clut=(X:cp[0].GetInt32(),Y:cp[1].GetInt32());
            Dictionary<int,(int X,int Y)>? pages=null;
            if(row.GetProperty("taskPagesEnabled").GetBoolean() && row.GetProperty("actorPageTable").ValueKind==JsonValueKind.Array)
            {pages=new();int i=0;foreach(var entry in row.GetProperty("actorPageTable").EnumerateArray())pages[i++]=(entry[0].GetInt32(),entry[1].GetInt32());}
            byte[] parts=Convert.FromHexString(row.GetProperty("partsBeforeHex").GetString()!);
            int frame=row.GetProperty("frame").GetInt32();var uploads=new List<SpriteUpload>();
            int count=bank.BuildParts(frame,parts,new SpritePlace(origin,clut),row.GetProperty("semi").GetInt32(),row.GetProperty("colour").GetUInt32(),row.GetProperty("scale").GetInt32(),row.GetProperty("palettes").GetBoolean(),row.GetProperty("variant").GetInt32(),pages,uploads,out _,out _);
            Check(count==row.GetProperty("partCount").GetInt32(),"Native part count differs.");
            Check(parts.SequenceEqual(Convert.FromHexString(row.GetProperty("partsAfterHex").GetString()!)),"Native entire part records differ.");
            var picture=bank.Frame(frame,new SpriteSheet(vram,origin,pages,clut),row.GetProperty("variant").GetInt32());
            Check(picture.Pieces.Count==count,"Rendered piece count differs.");int piece=0;
            foreach(var expected in row.GetProperty("parts").EnumerateArray())
            {
                var image=picture.Pieces[piece++].Image;int width=expected.GetProperty("width").GetInt32(),height=expected.GetProperty("height").GetInt32();
                Check(image.Width==width && image.Height==height,"Native rendered dimensions differ.");
                int depth=expected.GetProperty("depth").GetInt32(),packing=depth==0?4:2,bits=depth==0?4:8,u=expected.GetProperty("u").GetInt32(),v=expected.GetProperty("v").GetInt32();
                int pageX=expected.GetProperty("pageWordX").GetInt32(),pageY=expected.GetProperty("pageY").GetInt32(),palette=expected.GetProperty("clut").GetInt32();
                for(int y=0;y<height;y++)for(int x=0;x<width;x++)
                {
                    int xs=(u+x)&255,ys=(v+y)&255;ushort word=vram[pageX+xs/packing,pageY+ys];int index=(word>>(xs%packing*bits))&((1<<bits)-1);
                    byte[] rgba=new byte[4];PsxVram.Color(vram[((palette&63)<<4)+index,palette>>6],rgba);
                    Check(image.Pixels.AsSpan((y*width+x)*4,4).SequenceEqual(rgba),"Rendered pixel differs from original native tpage/UV/CLUT.");pixels++;
                }
            }
            cases++;
        }
        Console.WriteLine($"SPRITE_SHEET_NATIVE_PASS cases={cases} checks={checks} pixels={pixels} entire_parts=true native_page_uv_clut=true");
    }

}
