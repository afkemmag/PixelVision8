//   
// Copyright (c) Jesse Freeman, Pixel Vision 8. All rights reserved.  
//  
// Licensed under the Microsoft Public License (MS-PL) except for a few
// portions of the code. See LICENSE file in the project root for full 
// license information. Third-party libraries used by Pixel Vision 8 are 
// under their own licenses. Please refer to those libraries for details
// on the license they use.
//
// Contributors
// --------------------------------------------------------
// This is the official list of Pixel Vision 8 contributors:
//  
// Jesse Freeman - @jessefreeman
// Christina-Antoinette Neofotistou @CastPixel
// Drake Williams - @drakewill
// Christer Kaitila - @Kometbomb
// Shawn Rakowski - @shwany
//

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;

namespace PixelVision8.Workspace
{
    public sealed class ZipImportLimits
    {
        public static ZipImportLimits Default { get; } = new ZipImportLimits();

        public int MaxEntries { get; }
        public int MaxArchiveBytes { get; }
        public int MaxEntryBytes { get; }
        public long MaxExpandedBytes { get; }

        public ZipImportLimits(int maxEntries = 4096, int maxArchiveBytes = 64 * 1024 * 1024,
            int maxEntryBytes = 32 * 1024 * 1024, long maxExpandedBytes = 256 * 1024 * 1024)
        {
            if (maxEntries <= 0) throw new ArgumentOutOfRangeException(nameof(maxEntries));
            if (maxArchiveBytes <= 0) throw new ArgumentOutOfRangeException(nameof(maxArchiveBytes));
            if (maxEntryBytes <= 0) throw new ArgumentOutOfRangeException(nameof(maxEntryBytes));
            if (maxExpandedBytes <= 0) throw new ArgumentOutOfRangeException(nameof(maxExpandedBytes));
            MaxEntries = maxEntries;
            MaxArchiveBytes = maxArchiveBytes;
            MaxEntryBytes = maxEntryBytes;
            MaxExpandedBytes = maxExpandedBytes;
        }
    }

    public class ZipFileSystem : MemoryFileSystem
    {
        public string PhysicalRoot;

        private ZipFileSystem(ZipArchive archive, string extractPath, ZipImportLimits limits, byte[] buffer)
        {
            PhysicalRoot = Path.GetFullPath(extractPath);
            var entries = archive.Entries;
            if (entries.Count > limits.MaxEntries)
                throw new InvalidDataException("The archive contains too many entries.");

            long remaining = limits.MaxExpandedBytes;
            foreach (var entry in entries)
            {
                if (entry.FullName.Length > 4096)
                    throw new InvalidDataException("The archive contains an entry name that is too long.");

                // Older ZIP writers have emitted backslash separators and an explicit ./ root.
                var name = entry.FullName.Replace('\\', '/');
                while (name.StartsWith("./", StringComparison.Ordinal)) name = name.Substring(2);
                if (name.Length == 0 || name.StartsWith("__", StringComparison.Ordinal)) continue;
                var isDirectory = name.EndsWith("/", StringComparison.Ordinal);
                var segments = (isDirectory ? name.Substring(0, name.Length - 1) : name).Split('/');
                if (segments.Length > 128 || Array.Exists(segments,
                    segment => !PhysicalFileSystem.IsSafeSegment(segment, portable: true)))
                    throw new InvalidDataException("The archive contains an invalid entry name.");

                var path = WorkspacePath.Root.AppendPath(name);
                if (isDirectory)
                {
                    if (entry.Length != 0) throw new InvalidDataException("An archive directory contains file data.");
                    EnsureDirectory(path);
                    continue;
                }

                if (entry.Length < 0 || entry.Length > limits.MaxEntryBytes || entry.Length > remaining)
                    throw new InvalidDataException("The archive exceeds the expanded size limit.");
                if (Exists(path.ParentPath.AppendDirectory(path.EntityName)))
                    throw new InvalidDataException("An archive name denotes both a file and a directory.");
                EnsureDirectory(path.ParentPath);
                using (var source = entry.Open())
                using (var data = new MemoryStream())
                {
                    var copied = CopyBounded(source, data, entry.Length, buffer);
                    if (copied != entry.Length)
                        throw new InvalidDataException("An archive entry did not match its declared size.");
                    remaining -= copied;
                    // Preserve the legacy last-entry-wins behavior for exact duplicate file names.
                    ReplaceFileContents(path, data.ToArray());
                }
            }

            // Loading the archive is not a change that needs saving back to the file.
            Changed = false;
        }

        private void EnsureDirectory(WorkspacePath path)
        {
            var missing = new Stack<WorkspacePath>();
            while (!Exists(path))
            {
                var parent = path.ParentPath;
                if (Exists(parent.AppendFile(path.EntityName)))
                    throw new InvalidDataException("An archive name denotes both a file and a directory.");
                missing.Push(path);
                path = parent;
            }
            while (missing.Count != 0) CreateDirectory(missing.Pop());
        }

        private static long CopyBounded(Stream source, Stream destination, long limit, byte[] buffer)
        {
            long copied = 0;
            int read;
            while ((read = source.Read(buffer, 0, buffer.Length)) != 0)
            {
                if (read > limit - copied) throw new InvalidDataException("The archive exceeds the allowed byte count.");
                destination.Write(buffer, 0, read);
                copied += read;
            }
            return copied;
        }

        public static ZipFileSystem Open(string path) => Open(path, ZipImportLimits.Default);

        public static ZipFileSystem Open(string path, ZipImportLimits limits) => Open(File.OpenRead(path), limits);

        public static ZipFileSystem Open(FileStream s) => Open(s, ZipImportLimits.Default);

        public static ZipFileSystem Open(FileStream s, ZipImportLimits limits)
        {
            if (s == null) throw new ArgumentNullException(nameof(s));
            return Open(s, s.Name, limits);
        }

        public static ZipFileSystem Open(Stream s, string name) => Open(s, name, ZipImportLimits.Default);

        public static ZipFileSystem Open(Stream s, string name, ZipImportLimits limits)
        {
            if (s == null) throw new ArgumentNullException(nameof(s));
            using (s)
            {
                if (limits == null) throw new ArgumentNullException(nameof(limits));
                var buffer = new byte[81920];
                if (s.CanSeek)
                {
                    if (s.Length > limits.MaxArchiveBytes)
                        throw new InvalidDataException("The archive exceeds the compressed size limit.");
                    using (var archive = new ZipArchive(s, ZipArchiveMode.Read, leaveOpen: true))
                        return new ZipFileSystem(archive, name, limits, buffer);
                }

                // ZipArchive otherwise buffers non-seekable input without a limit.
                using (var data = new MemoryStream())
                {
                    CopyBounded(s, data, limits.MaxArchiveBytes, buffer);
                    data.Position = 0;
                    using (var archive = new ZipArchive(data, ZipArchiveMode.Read, leaveOpen: true))
                        return new ZipFileSystem(archive, name, limits, buffer);
                }
            }
        }
    }
}
