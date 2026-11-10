using Godot;
using System;
using System.Globalization;
using System.Text.Json;
using Wol.Engine.Flow;
using Wol.Engine.World;

namespace Xeno;

public sealed partial class XenoSceneBindings
{
    private Func<XenoWorld, XenoPresentation> BindDialogue(JsonElement command)
    {
        string type = command.GetProperty("type").GetString()!; var args = command.GetProperty("args");
        string actorId = args.GetProperty("actor").GetString()!; var scene = _scene; var field = Field;
        foreach (var property in args.EnumerateObject())
        {
            bool accepted = property.Name == "actor" || type switch
            {
                "dialogue.open" => property.Name is "message" or "style" or "flags" or "mode" or "anchor" or "copy_portrait" or "dismiss_on_confirm",
                "dialogue.portrait" => property.Name is "character" or "clear" or "characters",
                "dialogue.choices" => property.Name is "first" or "last", _ => false
            };
            if (!accepted) throw new ArgumentException("Unbound " + type + " argument: " + property.Name);
        }
        Func<XenoWorld, FieldDialogueStyle> style = world => world.Battle != null || field.Cinematic != null ? new() { X = 32767, Y = 32767, Width = 16, Height = 8, Flags = 496 } : default;
        if (args.TryGetProperty("style", out var configured))
        {
            var initial = new FieldDialogueStyle { X = configured.TryGetProperty("x", out var x) ? x.GetDouble() : 0, Y = configured.TryGetProperty("y", out var y) ? y.GetDouble() : 0,
                Width = configured.TryGetProperty("width", out var width) ? width.GetDouble() : 0, Height = configured.TryGetProperty("height", out var height) ? height.GetDouble() : 0, Flags = configured.TryGetProperty("flags", out var flags) ? flags.GetUInt32() : 0 };
            foreach (var property in configured.EnumerateObject()) if (property.Name is not ("x" or "y" or "width" or "height" or "flags")) throw new ArgumentException("Unbound original dialogue style field.");
            bool hasX = configured.TryGetProperty("x", out _), hasY = configured.TryGetProperty("y", out _), hasWidth = configured.TryGetProperty("width", out _), hasHeight = configured.TryGetProperty("height", out _), hasFlags = configured.TryGetProperty("flags", out _);
            var sizing=initial;
            if (_battlePresentation) { if (!hasWidth) sizing.Width=16; if (!hasHeight) sizing.Height=8; }
            _dialogueStyles.Add(sizing);
            style = world =>
            {
                var value = initial;
                if (world.Battle != null || field.Cinematic != null) { if (!hasX) value.X = 32767; if (!hasY) value.Y = 32767; if (!hasWidth) value.Width = 16; if (!hasHeight) value.Height = 8; if (!hasFlags) value.Flags = 496; }
                return value;
            };
        }
        Func<XenoWorld,long>? messageIndex=null,portraitIndex=null; var numberRegisters=new Func<XenoWorld,long>?[4];
        if (command.TryGetProperty("args_from", out var operands))
            foreach (var operand in operands.EnumerateObject())
            {
                if (type=="dialogue.portrait" && operand.Name=="character") { portraitIndex=IntegerPath(operand.Value); continue; }
                if (type=="dialogue.open" && operand.Name=="message") { messageIndex=IntegerPath(operand.Value); continue; }
                if (type=="dialogue.open" && operand.Name is "number0" or "number1" or "number2" or "number3") { numberRegisters[operand.Name[^1]-'0']=IntegerPath(operand.Value); continue; }
                if (type != "dialogue.open" || operand.Name != "style") throw new ArgumentException("Unbound dialogue operand: " + operand.Name);
                var path = operand.Value;
                if (path.GetArrayLength()==2 && path[0].GetString()=="presentation" && path[1].GetString()=="dialogue_style" && field.Cinematic is { } cinematic) { style=_=>cinematic.Dialogue; continue; }
                if (path.GetArrayLength() != 3 || path[0].GetString() != "entities" || path[2].GetString() != "dialogue_style") throw new ArgumentException("A dialogue style needs its actual actor record.");
                int id = int.Parse(path[1].GetString()!, CultureInfo.InvariantCulture); if ((uint)id >= field.Entities.Length) throw new ArgumentException("Unknown dialogue style actor.");
                style = _ => field.Entities[id].Dialogue;
            }
        XenoPresentationAction execute;
        switch (type)
        {
            case "dialogue.portrait":
                scene.PrepareDialogue(actorId);
                if (portraitIndex!=null)
                {
                    var resources=args.GetProperty("characters");
                    var portraits=new DialoguePortrait?[91];
                    foreach (var resource in resources.EnumerateArray())
                    {
                        int character=resource.GetInt32();
                        if ((uint)character>=portraits.Length || portraits[character]!=null) throw new ArgumentException("Invalid installed portrait selection.");
                        if (!_portraits.TryGetValue(character,out var preparedPortrait))
                        {
                            var left=_loadPortrait?.Invoke(character,false)??throw new ArgumentException("Missing installed dialogue portrait.");
                            var right=_loadPortrait?.Invoke(character,true)??throw new ArgumentException("Missing installed dialogue portrait.");
                            preparedPortrait=new(null,left,right,false,true); _portraits.Add(character,preparedPortrait);
                        }
                        portraits[character]=preparedPortrait;
                    }
                    execute=(XenoWorld world,in PresentationReceipt _) =>
                    {
                        long character=portraitIndex(world);
                        if (character==252) { scene.SetDialoguePortrait(actorId,default); return Error.Ok; }
                        if (character is >=253 and <=255)
                        {
                            int slot=(int)character-253;
                            if (slot>=world.PartyCount) { scene.SetDialoguePortrait(actorId,default); return Error.Ok; }
                            character=world.PartyIdentity(slot);
                        }
                        if ((ulong)character>=(ulong)portraits.Length || portraits[character] is not { } selected) return Error.FileMissingDependencies;
                        scene.SetDialoguePortrait(actorId,selected); return Error.Ok;
                    };
                }
                else
                {
                    DialoguePortrait portrait=default;
                    if (!args.TryGetProperty("clear",out var clear) || !clear.GetBoolean())
                    {
                        int character=args.GetProperty("character").GetInt32();
                        if (!_portraits.TryGetValue(character,out portrait))
                        {
                            var left=_loadPortrait?.Invoke(character,false)??throw new ArgumentException("Missing installed dialogue portrait.");
                            var right=_loadPortrait?.Invoke(character,true)??throw new ArgumentException("Missing installed dialogue portrait.");
                            portrait=new(null,left,right,false,true); _portraits.Add(character,portrait);
                        }
                    }
                    execute=(XenoWorld _,in PresentationReceipt _)=> { scene.SetDialoguePortrait(actorId,portrait); return Error.Ok; };
                }
                break;
            case "dialogue.choices":
                scene.PrepareDialogue(actorId);
                int first = args.GetProperty("first").GetInt32(), last = args.GetProperty("last").GetInt32();
                if (first < 0 || last < first) throw new ArgumentException("Invalid original dialogue choice interval.");
                execute = (XenoWorld _, in PresentationReceipt _) => { scene.SetDialogueChoices(actorId, first, last, wrap: true, highlight: new Color(1, 30f / 128, 1)); return Error.Ok; }; break;
            case "dialogue.close": execute = (XenoWorld _, in PresentationReceipt _) => { scene.CloseDialogue(actorId); return Error.Ok; }; break;
            default:
                var sourceMessage=args.GetProperty("message");
                DialogueMessage?[] messages; DialogueNumberTemplate?[] numbered; int numberMask=0;
                if (sourceMessage.TryGetProperty("variants",out var variants))
                {
                    if (messageIndex==null || variants.GetArrayLength()==0) throw new ArgumentException("A dialogue variant needs its bound source parameter.");
                    int maximum=0;
                    foreach (var variant in variants.EnumerateArray())
                    {
                        int index=variant.GetProperty("index").GetInt32();
                        if (index is <0 or >1279) throw new ArgumentException("Invalid original dialogue name index."); maximum=Math.Max(maximum,index);
                    }
                    messages=new DialogueMessage?[maximum+1]; numbered=new DialogueNumberTemplate?[maximum+1];
                    foreach (var variant in variants.EnumerateArray())
                    {
                        int index=variant.GetProperty("index").GetInt32();
                        if (messages[index]!=null || numbered[index]!=null) throw new ArgumentException("Duplicate installed dialogue name index.");
                        numbered[index]=DialogueNumberTemplate.Load(variant.GetProperty("message"));
                        if (numbered[index] is { } template) numberMask|=template.RegisterMask; else messages[index]=DialogueMessage.Load(variant.GetProperty("message"));
                    }
                }
                else
                {
                    if (messageIndex!=null) throw new ArgumentException("A dialogue parameter has no installed variants.");
                    numbered=[DialogueNumberTemplate.Load(sourceMessage)];
                    if (numbered[0] is { } template) { numberMask=template.RegisterMask; messages=[null]; } else messages=[DialogueMessage.Load(sourceMessage)];
                }
                for (int register=0;register<4;register++)
                    if ((numberMask>>register&1)!=0 != (numberRegisters[register]!=null)) throw new ArgumentException("A dialogue number control needs exactly its bound window register.");
                scene.PrepareDialogue(actorId);
                var font=scene.DialogueFont??ThemeDB.FallbackFont;
                foreach (var preparedMessage in messages)
                {
                    if (preparedMessage==null) continue;
                    foreach (var variant in _dialogueStyles) foreach (bool face in new[]{false,true})
                    {
                        var measure=variant.Measure(preparedMessage.Columns,preparedMessage.Lines,_battlePresentation,face);
                        preparedMessage.Layout(font,new Vector2(measure.Width-16-(face?Math.Min(64,measure.Width-8):0),measure.Height-12));
                    }
                }
                uint literalFlags = args.TryGetProperty("flags", out var flags) ? flags.GetUInt32() : 0;
                string anchor = args.TryGetProperty("anchor", out var explicitAnchor) ? explicitAnchor.GetString()! : actorId;
                bool copyPortrait = args.TryGetProperty("copy_portrait", out var copy) && copy.GetBoolean(); string portraitActor = copyPortrait ? anchor : actorId;
                int openingMode = args.TryGetProperty("mode", out var mode) ? mode.GetInt32() : 0;
                bool dismiss = !args.TryGetProperty("dismiss_on_confirm", out var confirm) || confirm.GetBoolean();
                execute = (XenoWorld world, in PresentationReceipt _) =>
                {
                    DialogueMessage message; long messageKey=messageIndex?.Invoke(world)??0;
                    if ((ulong)messageKey>=(ulong)messages.Length) return Error.InvalidData;
                    if (numbered[messageKey] is { } template)
                    {
                        Span<long> words=stackalloc long[4];
                        for (int register=0;register<4;register++) words[register]=numberRegisters[register]?.Invoke(world)??0;
                        message=template.Open(words);
                    }
                    else if (messages[messageKey] is { } selected) message=selected;
                    else return Error.InvalidData;
                    var current = style(world); uint flags = literalFlags; DialogueStyle layout;
                    if (world.Battle != null || field.Cinematic != null)
                    {
                        if (flags == 0) flags = current.Flags;
                        bool face = scene.DialoguePortraits.ContainsKey(actorId) && (flags & 2) == 0;
                        var measure=current.Measure(message.Columns,message.Lines,true,face); int width=measure.Width,height=measure.Height;
                        float x = current.X == 32767 ? 160 - width / 2 : (float)current.X, y = current.Y == 32767 ? ((flags & 4) != 0 ? 140 : 16) : (float)current.Y;
                        layout = new(new(x, y), new(width, height), new(8, 8), ShowPortrait: face, PortraitRight: (flags & 1) != 0, DismissOnConfirm: dismiss);
                    }
                    else
                    {
                        flags = flags != 0 ? (current.Flags & 0xff00) | flags : current.Flags;
                        bool face = scene.DialoguePortraits.ContainsKey(portraitActor) && (flags & 2) == 0;
                        var measure=current.Measure(message.Columns,message.Lines,false,face); int lines=measure.Lines,width=measure.Width;
                        var point = new Vector2(160, 112);
                        if (scene.Actors.TryGetValue(anchor, out var view))
                        {
                            var position = view.GlobalPosition + Vector3.Up;
                            if (Math.Abs(scene.Camera.ToLocal(position).Z) > .000001f && !scene.Camera.IsPositionBehind(position)) point = scene.Camera.UnprojectPosition(position) * new Vector2(320, 224) / scene.GetViewport().GetVisibleRect().Size;
                        }
                        int positionMode = (int)((flags >> 4) & 3); bool top = positionMode == 1 || positionMode == 0 && point.Y > 112;
                        float x = Mathf.Clamp(point.X - width / 2f, 12, 308 - width), y = top ? point.Y - lines * 14 - 36 : point.Y + 48;
                        if (face) y = top ? 16 : 148; if (openingMode == 3) y = top ? 20 : 148; y = Mathf.Clamp(y, 16, 204 - lines * 14);
                        if (current.X != 0) x = (float)current.X; if (current.Y != 0) y = (float)current.Y;
                        layout = new(new(x, y - 8), new(width,measure.Height), new(8, 8), Frameless: (flags & 0x40) != 0, ShowPortrait: face, PortraitRight: (flags & 4) != 0, PortraitActor: portraitActor, DismissOnConfirm: dismiss);
                    }
                    return scene.OpenDialogue(actorId, message, layout);
                }; break;
        }
        var instruction = new XenoPresentation(execute); return _ => instruction;
    }
}
