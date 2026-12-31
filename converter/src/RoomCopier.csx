using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UndertaleModLib;
using UndertaleModLib.Models;

public class RoomCopier
{
    private readonly UndertaleData original;
    private readonly UndertaleData mod;
    private readonly UndertaleData port;
    private readonly AssetCopier assets;
    private readonly IDictionary<string, string> originalCode;
    private readonly IDictionary<string, string> modCode;
    private readonly bool listsCreationOrder;
    private uint nextLayer;
    private uint nextInstance;

    public List<(UndertaleCode Entry, string Text)> Code { get; } = new List<(UndertaleCode Entry, string Text)>();

    public RoomCopier(UndertaleData original, UndertaleData mod, UndertaleData port, AssetCopier assets, IDictionary<string, string> originalCode, IDictionary<string, string> modCode)
    {
        this.original = original;
        this.mod = mod;
        this.port = port;
        this.assets = assets;
        this.originalCode = originalCode;
        this.modCode = modCode;
        listsCreationOrder = port.Rooms.Any(room => room.InstanceCreationOrderIDs?.InstanceIDs?.Count > 0);
        nextLayer = port.Rooms.SelectMany(room => room.Layers).Max(layer => layer.LayerId) + 1000;
        nextInstance = Math.Max(port.GeneralInfo.LastObj, port.Rooms.SelectMany(room => room.GameObjects).Max(instance => instance.InstanceID)) + 1;
    }

    public void Copy()
    {
        foreach (UndertaleRoom source in mod.Rooms.Where(source => source != null))
        {
            UndertaleRoom before = original.Rooms.ByName(source.Name.Content);
            UndertaleRoom target = port.Rooms.ByName(source.Name.Content);
            if (before != null && target != null && Describe(before, originalCode) == Describe(source, modCode))
            {
                continue;
            }
            CopyRoom(source, target ?? CreateRoom(source));
        }
        port.GeneralInfo.LastObj = nextInstance;
    }

    private static string TextOf(UndertaleCode code, IDictionary<string, string> texts)
    {
        return code != null && texts.TryGetValue(code.Name.Content, out string text) ? text ?? "" : "";
    }

    private static string Describe(UndertaleRoom room, IDictionary<string, string> code)
    {
        var text = new StringBuilder();
        text.Append($"{room.Width}x{room.Height} {room.Persistent} {room.Speed}|{TextOf(room.CreationCodeId, code)}\n");
        foreach (var layer in room.Layers)
        {
            text.Append($"{layer.LayerType} {layer.LayerName.Content} {layer.LayerDepth} {layer.XOffset} {layer.YOffset} {layer.HSpeed} {layer.VSpeed} {layer.IsVisible}\n");
            if (layer.InstancesData != null)
            {
                foreach (var instance in layer.InstancesData.Instances.Where(instance => instance.ObjectDefinition != null))
                {
                    text.Append($"{instance.ObjectDefinition.Name.Content} {instance.X} {instance.Y} {instance.ScaleX} {instance.ScaleY} {instance.Color} {instance.Rotation} {instance.ImageIndex}");
                    text.Append($"|{TextOf(instance.CreationCode, code)}|{TextOf(instance.PreCreateCode, code)}\n");
                }
            }
            if (layer.TilesData != null)
            {
                text.Append($"{layer.TilesData.Background?.Name.Content} {layer.TilesData.TilesX}x{layer.TilesData.TilesY}");
                foreach (uint tile in layer.TilesData.TileData.SelectMany(row => row))
                {
                    text.Append(' ').Append(tile);
                }
                text.Append('\n');
            }
            if (layer.BackgroundData != null)
            {
                var background = layer.BackgroundData;
                text.Append($"{background.Sprite?.Name.Content} {background.Visible} {background.TiledHorizontally} {background.TiledVertically} {background.Stretch} {background.Color}\n");
            }
            if (layer.AssetsData != null)
            {
                foreach (var sprite in layer.AssetsData.Sprites)
                {
                    text.Append($"{sprite.Sprite?.Name.Content} {sprite.X} {sprite.Y} {sprite.ScaleX} {sprite.ScaleY} {sprite.Color} {sprite.Rotation}\n");
                }
            }
        }
        return text.ToString();
    }

    private UndertaleRoom CreateRoom(UndertaleRoom source)
    {
        var room = new UndertaleRoom
        {
            Name = port.Strings.MakeString(source.Name.Content),
            Caption = port.Rooms[0].Caption,
            Flags = port.Rooms.ByName("tower_1").Flags
        };
        room.Backgrounds.Clear();
        room.Tiles.Clear();
        room.Views.Clear();
        port.Rooms.Add(room);
        port.GeneralInfo.RoomOrder.Add(new UndertaleResourceById<UndertaleRoom, UndertaleChunkROOM>(room));
        foreach (var view in source.Views)
        {
            room.Views.Add(new UndertaleRoom.View
            {
                Enabled = view.Enabled,
                ViewX = view.ViewX,
                ViewY = view.ViewY,
                ViewWidth = view.ViewWidth,
                ViewHeight = view.ViewHeight,
                PortX = view.PortX,
                PortY = view.PortY,
                PortWidth = view.PortWidth,
                PortHeight = view.PortHeight,
                BorderX = view.BorderX,
                BorderY = view.BorderY,
                SpeedX = view.SpeedX,
                SpeedY = view.SpeedY,
                ObjectId = assets.Find(view.ObjectId)
            });
        }
        return room;
    }

    private void CopyRoom(UndertaleRoom source, UndertaleRoom target)
    {
        target.Width = source.Width;
        target.Height = source.Height;
        target.Persistent = source.Persistent;
        target.BackgroundColor = source.BackgroundColor;
        target.DrawBackgroundColor = source.DrawBackgroundColor;
        target.CreationCodeId = AddCode(source, source.CreationCodeId);
        target.GameObjects.Clear();
        target.Layers.Clear();

        var newIds = new Dictionary<uint, uint>();
        foreach (var layer in source.Layers)
        {
            var copy = new UndertaleRoom.Layer
            {
                LayerName = port.Strings.MakeString(layer.LayerName.Content),
                LayerId = nextLayer++,
                LayerType = layer.LayerType,
                LayerDepth = layer.LayerDepth,
                XOffset = layer.XOffset,
                YOffset = layer.YOffset,
                HSpeed = layer.HSpeed,
                VSpeed = layer.VSpeed,
                IsVisible = layer.IsVisible,
                EffectEnabled = true,
                ParentRoom = target
            };
            copy.Data = CopyLayer(source, layer, copy, target, newIds);
            if (copy.Data != null)
            {
                target.Layers.Add(copy);
            }
        }
        SortInstances(source, target, newIds);
    }

    private UndertaleRoom.Layer.LayerData CopyLayer(UndertaleRoom source, UndertaleRoom.Layer layer, UndertaleRoom.Layer copy, UndertaleRoom target, Dictionary<uint, uint> newIds)
    {
        if (layer.InstancesData != null)
        {
            return CopyInstances(source, layer.InstancesData, target, newIds);
        }
        if (layer.TilesData != null)
        {
            var tiles = layer.TilesData;
            return new UndertaleRoom.Layer.LayerTilesData
            {
                Background = tiles.Background == null ? null : port.Backgrounds.ByName(tiles.Background.Name.Content),
                TilesX = tiles.TilesX,
                TilesY = tiles.TilesY,
                TileData = tiles.TileData.Select(row => row.ToArray()).ToArray()
            };
        }
        if (layer.BackgroundData != null)
        {
            var background = layer.BackgroundData;
            return new UndertaleRoom.Layer.LayerBackgroundData
            {
                ParentLayer = copy,
                Visible = background.Visible,
                Foreground = background.Foreground,
                Sprite = assets.Find(background.Sprite),
                TiledHorizontally = background.TiledHorizontally,
                TiledVertically = background.TiledVertically,
                Stretch = background.Stretch,
                Color = background.Color,
                FirstFrame = background.FirstFrame,
                AnimationSpeed = background.AnimationSpeed,
                AnimationSpeedType = background.AnimationSpeedType
            };
        }
        return layer.AssetsData != null ? CopySprites(layer.AssetsData) : null;
    }

    private UndertaleRoom.Layer.LayerInstancesData CopyInstances(UndertaleRoom source, UndertaleRoom.Layer.LayerInstancesData layer, UndertaleRoom target, Dictionary<uint, uint> newIds)
    {
        var result = new UndertaleRoom.Layer.LayerInstancesData();
        foreach (var instance in layer.Instances)
        {
            UndertaleGameObject definition = assets.Find(instance.ObjectDefinition);
            if (definition == null)
            {
                continue;
            }

            var copy = new UndertaleRoom.GameObject
            {
                X = instance.X,
                Y = instance.Y,
                ObjectDefinition = definition,
                InstanceID = nextInstance++,
                ScaleX = instance.ScaleX,
                ScaleY = instance.ScaleY,
                Color = instance.Color,
                Rotation = instance.Rotation,
                ImageSpeed = instance.ImageSpeed,
                ImageIndex = instance.ImageIndex,
                CreationCode = AddCode(source, instance.CreationCode),
                PreCreateCode = AddCode(source, instance.PreCreateCode)
            };
            newIds[instance.InstanceID] = copy.InstanceID;
            result.Instances.Add(copy);
            target.GameObjects.Add(copy);
        }
        return result;
    }

    private UndertaleRoom.Layer.LayerAssetsData CopySprites(UndertaleRoom.Layer.LayerAssetsData layer)
    {
        var result = new UndertaleRoom.Layer.LayerAssetsData
        {
            LegacyTiles = new UndertalePointerList<UndertaleRoom.Tile>(),
            Sprites = new UndertalePointerList<UndertaleRoom.SpriteInstance>(),
            Sequences = new UndertalePointerList<UndertaleRoom.SequenceInstance>(),
            NineSlices = new UndertalePointerList<UndertaleRoom.SpriteInstance>(),
            ParticleSystems = new UndertalePointerList<UndertaleRoom.ParticleSystemInstance>(),
            TextItems = new UndertalePointerList<UndertaleRoom.TextItemInstance>()
        };
        foreach (var instance in layer.Sprites)
        {
            UndertaleSprite sprite = assets.Find(instance.Sprite);
            if (sprite == null)
            {
                continue;
            }
            result.Sprites.Add(new UndertaleRoom.SpriteInstance
            {
                Name = port.Strings.MakeString(instance.Name.Content),
                Sprite = sprite,
                X = instance.X,
                Y = instance.Y,
                ScaleX = instance.ScaleX,
                ScaleY = instance.ScaleY,
                Color = instance.Color,
                AnimationSpeed = instance.AnimationSpeed,
                AnimationSpeedType = instance.AnimationSpeedType,
                FrameIndex = instance.FrameIndex,
                Rotation = instance.Rotation
            });
        }
        return result;
    }

    private void SortInstances(UndertaleRoom source, UndertaleRoom target, Dictionary<uint, uint> newIds)
    {
        var instances = target.GameObjects.ToDictionary(instance => instance.InstanceID);
        List<uint> order = source.GameObjects
            .Select(instance => instance.InstanceID)
            .Where(newIds.ContainsKey)
            .Select(id => newIds[id])
            .Union(instances.Keys)
            .ToList();

        target.GameObjects.Clear();
        foreach (uint id in order)
        {
            target.GameObjects.Add(instances[id]);
        }

        target.InstanceCreationOrderIDs ??= new UndertaleRoom.InstanceIDList { InstanceIDs = new UndertaleObservableList<uint>() };
        target.InstanceCreationOrderIDs.InstanceIDs.Clear();
        if (listsCreationOrder)
        {
            foreach (uint id in order)
            {
                target.InstanceCreationOrderIDs.InstanceIDs.Add(id);
            }
        }
    }

    private UndertaleCode AddCode(UndertaleRoom room, UndertaleCode source)
    {
        string text = TextOf(source, modCode);
        if (text.Trim() == "")
        {
            return null;
        }
        UndertaleCode entry = UndertaleCode.CreateEmptyEntry(port, $"gml_RoomCC_{room.Name.Content}_mod{Code.Count}_Create");
        Code.Add((entry, text));
        return entry;
    }
}
