using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using AsynCUDA13.Shared.Interfaces;

namespace AsynCUDA13.Media
{
    public class ImageObj : IDisposable, IMediaObj
    {
        private static readonly PixelFormat ImagePixelFormat = PixelFormat.Format32bppArgb;

        public Guid Id { get; } = Guid.NewGuid();
        public DateTime CreatedAt { get; } = DateTime.UtcNow;

        public string FilePath { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;

        public Bitmap? Img { get; set; }
        public int Width { get; set; } = 0;
        public int Height { get; set; } = 0;
        public int Channels { get; set; } = 4;
        public int Bitdepth { get; set; } = 0;

        private long SizeInBytes => this.Width * this.Height * this.Channels * (this.Bitdepth / 8);
        public float SizeMb => this.SizeInBytes / (1024f * 1024f);
        public string DataType => "byte";
        public string DataStructure => "[]";
        public string Base64Image(string format = "bmp", bool keepImage = true) => this.AsBase64ImageAsync(format, keepImage).Result;

        public long Pointer { get; set; } = nint.Zero;
        public string PointerHex => this.Pointer == nint.Zero ? "0" : this.Pointer.ToString("X");
        public string Meta { get; set; } = string.Empty;

        public bool OnHost => this.Pointer == nint.Zero && this.Img != null;
        public bool OnDevice => this.Pointer != nint.Zero && this.Img == null;

        public double ElapsedProcessingTime { get; set; } = 0.0;
        public float ScalingFactor { get; set; }

        private readonly object lockObj = new();

        public ImageObj(string filePath)
        {
            this.FilePath = filePath;
            this.Name = Path.GetFileNameWithoutExtension(filePath);

            try
            {
                using Bitmap loadedImage = new(filePath);
                this.SetLoadedImage(loadedImage);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error loading image {filePath}: {ex.Message}");
                this.Img = null;
            }
        }

        public ImageObj(Stream imageStream, string name = "UnbenanntesBild")
        {
            this.Name = name;
            this.FilePath = string.Empty;

            try
            {
                using Bitmap loadedImage = new(imageStream);
                this.SetLoadedImage(loadedImage);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error loading image stream '{name}': {ex.Message}");
                this.Img = null;
            }
        }

        public ImageObj(int width, int height, string hexColor = "#00000000")
        {
            this.Name = "image_" + this.Id.ToString();
            this.Width = width;
            this.Height = height;
            this.Channels = 4;
            this.Bitdepth = 32;
            this.FilePath = string.Empty;
            this.ScalingFactor = 1.0f;

            try
            {
                this.Img = CreateBitmap(width, height, ImageCollection.GetDrawingColor(hexColor));
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error creating image with size {width}x{height} and color {hexColor}: {ex.Message}");
                this.Img = null;
                this.Dispose();
            }
        }

        public ImageObj(IEnumerable<Byte> rawPixelData, int width, int height, string name = "UnbenanntesBild")
        {
            this.Name = name;
            this.FilePath = string.Empty;

            try
            {
                this.Img = CreateBitmapFromRgba(rawPixelData.ToArray(), width, height);
                this.Width = this.Img.Width;
                this.Height = this.Img.Height;
                this.Channels = 4;
                this.Bitdepth = 32;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Fehler beim Erstellen des Bildes aus rohen Daten: {ex.Message}");
                this.Img = null;
            }
        }

        public async Task<string> AsBase64ImageAsync(string format = "bmp", bool keepImage = true)
        {
            Bitmap? imageClone;
            lock (this.lockObj)
            {
                imageClone = this.Img is null ? null : CloneAsArgb(this.Img);
            }

            if (imageClone is null)
            {
                return string.Empty;
            }

            try
            {
                using (imageClone)
                using (var ms = new MemoryStream())
                {
                    await Task.Run(() => imageClone.Save(ms, GetImageFormat(format)));
                    return Convert.ToBase64String(ms.ToArray());
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Base64 conversion error: {ex}");
                return string.Empty;
            }
            finally
            {
                if (!keepImage)
                {
                    this.ReleaseImage();
                }
            }
        }

        public async Task<IEnumerable<Byte>> GetBytesAsync(bool keepImage = false)
        {
            Bitmap? imageClone;
            lock (this.lockObj)
            {
                imageClone = this.Img is null ? null : CloneAsArgb(this.Img);
            }

            if (imageClone is null)
            {
                return [];
            }

            using (imageClone)
            {
                byte[] bytes = await Task.Run(() => CopyRgbaPixels(imageClone));
                if (!keepImage)
                {
                    this.ReleaseImage();
                }

                return bytes;
            }
        }

        public async Task<Bitmap?> SetImageAsync(IEnumerable<Byte> bytes, bool keepPointer = false)
        {
            this.ReleaseImage();

            try
            {
                byte[] pixelData = bytes.ToArray();
                Bitmap image = await Task.Run(() => CreateBitmapFromRgba(pixelData, this.Width, this.Height));

                lock (this.lockObj)
                {
                    this.Img = image;
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error setting image from bytes: {ex.Message}");
                this.Img = null;
                return null;
            }
            finally
            {
                if (!keepPointer)
                {
                    this.Pointer = nint.Zero;
                }

                await Task.Yield();
            }

            return this.Img;
        }

        public ImageObj Clone()
        {
            ImageObj clone = new(this.Width, this.Height)
            {
                FilePath = this.FilePath,
                Name = this.Name,
                Channels = this.Channels,
                Bitdepth = this.Bitdepth,
                Pointer = this.Pointer,
                Meta = this.Meta,
                ScalingFactor = this.ScalingFactor,
                ElapsedProcessingTime = this.ElapsedProcessingTime
            };

            lock (this.lockObj)
            {
                if (this.Img is not null)
                {
                    clone.Img?.Dispose();
                    clone.Img = CloneAsArgb(this.Img);
                }
            }

            return clone;
        }

        public async Task<ImageObj> CloneAsync()
        {
            return await Task.Run(() => this.Clone());
        }

        public void Dispose()
        {
            this.ReleaseImage();
            this.Pointer = nint.Zero;
            GC.SuppressFinalize(this);
        }

        public async Task<string> ExportAsync(string filePath = "", string format = "bmp")
        {
            Bitmap? imageClone;
            lock (this.lockObj)
            {
                imageClone = this.Img is null ? null : CloneAsArgb(this.Img);
            }

            if (imageClone is null)
            {
                return string.Empty;
            }

            string extension = GetImageExtension(format);
            if (string.IsNullOrEmpty(filePath))
            {
                filePath = Path.Combine(Path.GetTempPath(), $"{this.Name}_{DateTime.Now:yyyyMMdd_HHmmss}.{extension}");
            }

            try
            {
                using (imageClone)
                {
                    string? directory = Path.GetDirectoryName(filePath);
                    if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
                    {
                        Directory.CreateDirectory(directory);
                    }

                    await using var fileStream = new FileStream(filePath, FileMode.Create, FileAccess.Write, FileShare.None, bufferSize: 4096, useAsync: true);
                    await Task.Run(() => imageClone.Save(fileStream, GetImageFormat(format)));
                }

                return filePath;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error exporting image: {ex.Message}");
                return string.Empty;
            }
        }

        public async Task<Byte[]> GetImageAsFileFormatAsync(ImageFormat? imageFormat = null)
        {
            Bitmap? imageClone;
            lock (this.lockObj)
            {
                imageClone = this.Img is null ? null : CloneAsArgb(this.Img);
            }

            if (imageClone is null)
            {
                return [];
            }

            using (imageClone)
            using (MemoryStream ms = new())
            {
                await Task.Run(() => imageClone.Save(ms, imageFormat ?? ImageFormat.Bmp));
                return ms.ToArray();
            }
        }

        public override string ToString()
        {
            return $"{this.Width}x{this.Height} px, {this.Channels} ch., {this.Bitdepth} Bits";
        }

        public async Task<Stream> GetImageStreamAsync(string format = "bmp")
        {
            Bitmap? imageClone;
            lock (this.lockObj)
            {
                imageClone = this.Img is null ? null : CloneAsArgb(this.Img);
            }

            if (imageClone is null)
            {
                return Stream.Null;
            }

            using (imageClone)
            {
                MemoryStream ms = new();
                await Task.Run(() => imageClone.Save(ms, GetImageFormat(format)));
                ms.Position = 0;
                return ms;
            }
        }

        public string GetPreview(int maxDimenions, string format = "jpg")
        {
            format = format.ToLowerInvariant() switch
            {
                "jpg" or "jpeg" => "jpg",
                "png" => "png",
                "bmp" => "bmp",
                _ => "png"
            };

            Bitmap? imageClone;
            lock (this.lockObj)
            {
                imageClone = this.Img is null ? null : CloneAsArgb(this.Img);
            }

            if (imageClone is null || maxDimenions <= 0)
            {
                imageClone?.Dispose();
                return string.Empty;
            }

            using (imageClone)
            {
                int newWidth;
                int newHeight;
                if (this.Width > this.Height)
                {
                    newWidth = maxDimenions;
                    newHeight = Math.Max(1, (int)(this.Height * ((float)maxDimenions / this.Width)));
                }
                else
                {
                    newHeight = maxDimenions;
                    newWidth = Math.Max(1, (int)(this.Width * ((float)maxDimenions / this.Height)));
                }

                using Bitmap previewImage = new(newWidth, newHeight, ImagePixelFormat);
                using Graphics graphics = Graphics.FromImage(previewImage);
                graphics.DrawImage(imageClone, new Rectangle(0, 0, newWidth, newHeight));

                using MemoryStream ms = new();
                previewImage.Save(ms, GetImageFormat(format));
                return Convert.ToBase64String(ms.ToArray());
            }
        }

        private void SetLoadedImage(Bitmap image)
        {
            Bitmap normalizedImage = CloneAsArgb(image);
            this.Img = normalizedImage;
            this.Width = normalizedImage.Width;
            this.Height = normalizedImage.Height;
            this.Channels = 4;
            this.Bitdepth = 32;
        }

        private void ReleaseImage()
        {
            Bitmap? image;
            lock (this.lockObj)
            {
                image = this.Img;
                this.Img = null;
            }

            image?.Dispose();
        }

        private static Bitmap CreateBitmap(int width, int height, Color color)
        {
            int rowLength = checked(width * 4);
            byte[] rgba = new byte[checked(rowLength * height)];
            for (int offset = 0; offset < rgba.Length; offset += 4)
            {
                rgba[offset] = color.R;
                rgba[offset + 1] = color.G;
                rgba[offset + 2] = color.B;
                rgba[offset + 3] = color.A;
            }

            return CreateBitmapFromRgba(rgba, width, height);
        }

        private static Bitmap CloneAsArgb(Bitmap image)
        {
            Rectangle bounds = new(0, 0, image.Width, image.Height);
            return image.PixelFormat == ImagePixelFormat
                ? (Bitmap)image.Clone()
                : image.Clone(bounds, ImagePixelFormat);
        }

        private static Bitmap CreateBitmapFromRgba(byte[] rgba, int width, int height)
        {
            int rowLength = checked(width * 4);
            int expectedLength = checked(rowLength * height);
            if (width <= 0 || height <= 0 || rgba.Length != expectedLength)
            {
                throw new ArgumentException("Pixel data length must match the image dimensions.", nameof(rgba));
            }

            Bitmap image = new(width, height, ImagePixelFormat);
            BitmapData? bitmapData = null;
            try
            {
                bitmapData = image.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.WriteOnly, ImagePixelFormat);
                try
                {
                    byte[] bgraRow = new byte[rowLength];
                    for (int y = 0; y < height; y++)
                    {
                        int sourceRowOffset = y * rowLength;
                        for (int x = 0; x < width; x++)
                        {
                            int pixelOffset = x * 4;
                            bgraRow[pixelOffset] = rgba[sourceRowOffset + pixelOffset + 2];
                            bgraRow[pixelOffset + 1] = rgba[sourceRowOffset + pixelOffset + 1];
                            bgraRow[pixelOffset + 2] = rgba[sourceRowOffset + pixelOffset];
                            bgraRow[pixelOffset + 3] = rgba[sourceRowOffset + pixelOffset + 3];
                        }

                        Marshal.Copy(bgraRow, 0, IntPtr.Add(bitmapData.Scan0, y * bitmapData.Stride), rowLength);
                    }
                }
                finally
                {
                    image.UnlockBits(bitmapData);
                }

                return image;
            }
            catch
            {
                image.Dispose();
                throw;
            }
        }

        private static byte[] CopyRgbaPixels(Bitmap image)
        {
            int rowLength = checked(image.Width * 4);
            byte[] rgba = new byte[checked(rowLength * image.Height)];
            BitmapData bitmapData = image.LockBits(new Rectangle(0, 0, image.Width, image.Height), ImageLockMode.ReadOnly, ImagePixelFormat);
            try
            {
                byte[] bgraRow = new byte[rowLength];
                for (int y = 0; y < image.Height; y++)
                {
                    Marshal.Copy(IntPtr.Add(bitmapData.Scan0, y * bitmapData.Stride), bgraRow, 0, rowLength);
                    int destinationRowOffset = y * rowLength;
                    for (int x = 0; x < image.Width; x++)
                    {
                        int pixelOffset = x * 4;
                        rgba[destinationRowOffset + pixelOffset] = bgraRow[pixelOffset + 2];
                        rgba[destinationRowOffset + pixelOffset + 1] = bgraRow[pixelOffset + 1];
                        rgba[destinationRowOffset + pixelOffset + 2] = bgraRow[pixelOffset];
                        rgba[destinationRowOffset + pixelOffset + 3] = bgraRow[pixelOffset + 3];
                    }
                }
            }
            finally
            {
                image.UnlockBits(bitmapData);
            }

            return rgba;
        }

        private static ImageFormat GetImageFormat(string format)
        {
            return format.ToLowerInvariant() switch
            {
                "png" => ImageFormat.Png,
                "jpeg" or "jpg" => ImageFormat.Jpeg,
                "gif" => ImageFormat.Gif,
                "tiff" or "tif" => ImageFormat.Tiff,
                _ => ImageFormat.Bmp
            };
        }

        private static string GetImageExtension(string format)
        {
            return format.ToLowerInvariant() switch
            {
                "png" => "png",
                "jpeg" or "jpg" => "jpg",
                "gif" => "gif",
                "tiff" or "tif" => "tiff",
                _ => "bmp"
            };
        }
    }
}