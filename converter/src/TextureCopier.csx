using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using ImageMagick;
using UndertaleModLib;
using UndertaleModLib.Models;
using UndertaleModLib.Util;

public class TextureCopier
{
    private const int PageSize = 2048;
    private const int Border = 2;
    private const int MaxThreads = 4;

    private readonly UndertaleData[] sources;
    private readonly UndertaleData port;
    private readonly GMImage.ImageFormat pageFormat;
    private readonly Dictionary<UndertaleTexturePageItem, UndertaleTexturePageItem> copies = new Dictionary<UndertaleTexturePageItem, UndertaleTexturePageItem>();
    private readonly List<UndertaleTexturePageItem> pending = new List<UndertaleTexturePageItem>();
    private readonly Dictionary<UndertaleEmbeddedTexture, string> pageHashes = new Dictionary<UndertaleEmbeddedTexture, string>();
    private readonly SemaphoreSlim threads = new SemaphoreSlim(MaxThreads);
    private readonly List<Task> encoding = new List<Task>();

    private ConcurrentDictionary<UndertaleTexturePageItem, string> itemHashes;
    private UndertaleEmbeddedTexture page;
    private byte[] pixels;
    private int nextX;
    private int nextY;
    private int rowHeight;

    public TextureCopier(UndertaleData original, UndertaleData mod, UndertaleData port)
    {
        sources = new[] { original, mod };
        this.port = port;
        pageFormat = port.EmbeddedTextures[0].TextureData.Image.Format;
    }

    public UndertaleTexturePageItem Copy(UndertaleTexturePageItem item)
    {
        if (item == null)
        {
            return null;
        }
        if (copies.TryGetValue(item, out UndertaleTexturePageItem copy))
        {
            return copy;
        }

        copy = new UndertaleTexturePageItem
        {
            Name = new UndertaleString("PageItem " + port.TexturePageItems.Count),
            TargetX = item.TargetX,
            TargetY = item.TargetY,
            TargetWidth = item.TargetWidth,
            TargetHeight = item.TargetHeight,
            BoundingWidth = item.BoundingWidth,
            BoundingHeight = item.BoundingHeight
        };
        port.TexturePageItems.Add(copy);
        copies[item] = copy;
        pending.Add(item);
        return copy;
    }

    public void WritePages()
    {
        foreach (var group in pending.GroupBy(item => item.TexturePage))
        {
            GMImage image = group.Key.TextureData.Image.ConvertToRawBgra();
            byte[] source = image.GetRawImageData().ToArray();
            foreach (UndertaleTexturePageItem item in group.OrderByDescending(item => item.SourceHeight))
            {
                Place(item, copies[item], source, image.Width);
            }
        }
        FinishPage();
        Task.WaitAll(encoding.ToArray());
        pending.Clear();
    }

    public bool AreEqual(UndertaleTexturePageItem a, UndertaleTexturePageItem b)
    {
        if (a == null || b == null)
        {
            return a == b;
        }
        if (a.TargetX != b.TargetX || a.TargetY != b.TargetY || a.TargetWidth != b.TargetWidth || a.TargetHeight != b.TargetHeight
            || a.SourceWidth != b.SourceWidth || a.SourceHeight != b.SourceHeight
            || a.BoundingWidth != b.BoundingWidth || a.BoundingHeight != b.BoundingHeight)
        {
            return false;
        }
        if (a.SourceX == b.SourceX && a.SourceY == b.SourceY && HashPage(a.TexturePage) == HashPage(b.TexturePage))
        {
            return true;
        }
        itemHashes ??= HashItems();
        return itemHashes[a] == itemHashes[b];
    }

    private string HashPage(UndertaleEmbeddedTexture texture)
    {
        if (!pageHashes.TryGetValue(texture, out string hash))
        {
            var stream = new MemoryStream();
            using (var writer = new BinaryWriter(stream))
            {
                texture.TextureData.Image.WriteToBinaryWriter(writer, false);
            }
            hash = Convert.ToHexString(SHA1.HashData(stream.ToArray()));
            pageHashes[texture] = hash;
        }
        return hash;
    }

    private ConcurrentDictionary<UndertaleTexturePageItem, string> HashItems()
    {
        var hashes = new ConcurrentDictionary<UndertaleTexturePageItem, string>();
        foreach (UndertaleData data in sources)
        {
            var pages = data.TexturePageItems.Where(item => item?.TexturePage != null).GroupBy(item => item.TexturePage);
            Parallel.ForEach(pages, new ParallelOptions { MaxDegreeOfParallelism = MaxThreads }, group =>
            {
                GMImage image = group.Key.TextureData.Image.ConvertToRawBgra();
                byte[] source = image.GetRawImageData().ToArray();
                foreach (UndertaleTexturePageItem item in group)
                {
                    using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA1);
                    for (int y = 0; y < item.SourceHeight; y++)
                    {
                        hash.AppendData(source, ((item.SourceY + y) * image.Width + item.SourceX) * 4, item.SourceWidth * 4);
                    }
                    hashes[item] = Convert.ToHexString(hash.GetHashAndReset());
                }
            });
        }
        return hashes;
    }

    private void Place(UndertaleTexturePageItem item, UndertaleTexturePageItem copy, byte[] source, int sourceWidth)
    {
        int x = item.SourceX;
        int y = item.SourceY;
        int width = item.SourceWidth;
        int height = item.SourceHeight;
        int limit = PageSize - Border * 2;
        if (width > limit || height > limit)
        {
            double scale = Math.Min((double)limit / width, (double)limit / height);
            source = Shrink(source, sourceWidth, item, scale, out width, out height);
            sourceWidth = width;
            x = 0;
            y = 0;
        }

        if (page != null && nextX + width + Border * 2 > PageSize)
        {
            nextX = 0;
            nextY += rowHeight;
            rowHeight = 0;
        }
        if (page == null || nextY + height + Border * 2 > PageSize)
        {
            FinishPage();
            StartPage();
        }

        for (int row = -1; row <= height; row++)
        {
            int from = ((y + Math.Clamp(row, 0, height - 1)) * sourceWidth + x) * 4;
            int to = ((nextY + Border + row) * PageSize + nextX + Border) * 4;
            Buffer.BlockCopy(source, from, pixels, to, width * 4);
            Buffer.BlockCopy(source, from, pixels, to - 4, 4);
            Buffer.BlockCopy(source, from + (width - 1) * 4, pixels, to + width * 4, 4);
        }

        copy.TexturePage = page;
        copy.SourceX = (ushort)(nextX + Border);
        copy.SourceY = (ushort)(nextY + Border);
        copy.SourceWidth = (ushort)width;
        copy.SourceHeight = (ushort)height;
        nextX += width + Border * 2;
        rowHeight = Math.Max(rowHeight, height + Border * 2);
    }

    private static byte[] Shrink(byte[] source, int sourceWidth, UndertaleTexturePageItem item, double scale, out int width, out int height)
    {
        width = Math.Max(1, (int)(item.SourceWidth * scale));
        height = Math.Max(1, (int)(item.SourceHeight * scale));
        var result = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
        {
            int row = (item.SourceY + (int)(y / scale)) * sourceWidth + item.SourceX;
            for (int x = 0; x < width; x++)
            {
                Buffer.BlockCopy(source, (row + (int)(x / scale)) * 4, result, (y * width + x) * 4, 4);
            }
        }
        return result;
    }

    private void StartPage()
    {
        nextX = 0;
        nextY = 0;
        rowHeight = 0;
        pixels = new byte[PageSize * PageSize * 4];
        page = new UndertaleEmbeddedTexture
        {
            Name = new UndertaleString("Texture " + port.EmbeddedTextures.Count),
            Scaled = 1
        };
        port.EmbeddedTextures.Add(page);
    }

    private void FinishPage()
    {
        if (page == null)
        {
            return;
        }

        UndertaleEmbeddedTexture texture = page;
        byte[] data = pixels;
        page = null;
        pixels = null;
        texture.TextureWidth = PageSize;
        texture.TextureHeight = PageSize;

        threads.Wait();
        encoding.Add(Task.Run(() =>
        {
            try
            {
                var settings = new MagickReadSettings { Width = PageSize, Height = PageSize, Format = MagickFormat.Bgra, Depth = 8 };
                using var image = new MagickImage(data, settings);
                texture.TextureData.Image = GMImage.FromMagickImage(image).ConvertToFormat(pageFormat);
            }
            finally
            {
                threads.Release();
            }
        }));
    }
}
