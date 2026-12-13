//   
// Copyright (c) Jesse Freeman, Pixel Vision 8. All rights reserved.  
//  
// Licensed under the Microsoft Public License (MS-PL) except for a few
// portions of the code. See LICENSE file in the project root for full 
// license information. Third-party libraries used by Pixel Vision 8 are 
// under their own licenses. Please refer to those libraries for details 
// on the license they use.
//
// Based on SharpFileSystem by Softwarebakery Copyright (c) 2013 under
// MIT license at https://github.com/bobvanderlinden/sharpfilesystem.
// Modified for PixelVision8 by Jesse Freeman
// 
// Contributors
// --------------------------------------------------------
// This is the official list of Pixel Vision 8 contributors:
//  
// Jesse Freeman - @JesseFreeman
// Christina-Antoinette Neofotistou @CastPixel
// Christer Kaitila - @McFunkypants
// Pedro Medeiros - @saint11
// Shawn Rakowski - @shwany
//

using System;
using System.Collections.Generic;
using System.IO;

namespace PixelVision8.Workspace
{
    public class MemoryFileSystem : IFileSystem
    {
        private readonly IDictionary<WorkspacePath, ISet<WorkspacePath>> _directories =
            new Dictionary<WorkspacePath, ISet<WorkspacePath>>();

        private readonly IDictionary<WorkspacePath, MemoryFile> _files =
            new Dictionary<WorkspacePath, MemoryFile>();

        public MemoryFileSystem()
        {
            _directories.Add(WorkspacePath.Root, new HashSet<WorkspacePath>());
        }

        /// <summary>
        ///     True after a file or directory was created, opened for writing or deleted. Used to skip
        ///     re-saving disks that did not change.
        /// </summary>
        public bool Changed { get; set; }

        public ICollection<WorkspacePath> GetEntities(WorkspacePath path)
        {
            if (!path.IsDirectory) throw new ArgumentException("The specified path is no directory.", "path");

            if (!_directories.TryGetValue(path, out var subentities)) throw new DirectoryNotFoundException();

            return subentities;
        }

        public bool Exists(WorkspacePath path)
        {
            return path.IsDirectory ? _directories.ContainsKey(path) : _files.ContainsKey(path);
        }

        public Stream CreateFile(WorkspacePath path)
        {
            return new MemoryFileStream(ReplaceFileContents(path, Array.Empty<byte>()));
        }

        internal MemoryFile ReplaceFileContents(WorkspacePath path, byte[] bytes)
        {
            if (!path.IsFile) throw new ArgumentException("The specified path is no file.", "path");

            if (!_directories.ContainsKey(path.ParentPath)) throw new DirectoryNotFoundException();

            _directories[path.ParentPath].Add(path);
            Changed = true;
            return _files[path] = new MemoryFile(bytes);
        }

        public Stream OpenFile(WorkspacePath path, FileAccess access)
        {
            if (!path.IsFile) throw new ArgumentException("The specified path is no file.", "path");

            if (!_files.TryGetValue(path, out var file)) throw new FileNotFoundException();

            if (access != FileAccess.Read) Changed = true;

            return new MemoryFileStream(file);
        }

        public void CreateDirectory(WorkspacePath path)
        {
            if (!path.IsDirectory) throw new ArgumentException("The specified path is no directory.", "path");

            if (_directories.ContainsKey(path))
                throw new ArgumentException("The specified directory-path already exists.", "path");

            if (!_directories.TryGetValue(path.ParentPath, out var subentities)) throw new DirectoryNotFoundException();

            subentities.Add(path);
            _directories[path] = new HashSet<WorkspacePath>();
            Changed = true;
        }

        public void Delete(WorkspacePath path)
        {
            if (path.IsRoot) throw new ArgumentException("The root cannot be deleted.");

            bool removed;
            if (path.IsDirectory)
                removed = _directories.Remove(path);
            else
                removed = _files.Remove(path);

            if (!removed) throw new ArgumentException("The specified path does not exist.");

            var parent = _directories[path.ParentPath];
            parent.Remove(path);
            Changed = true;
        }

        public void Dispose()
        {
        }

        public class MemoryFile
        {
            public MemoryFile()
                : this(new byte[0])
            {
            }

            public MemoryFile(byte[] content)
            {
                Content = content;
            }

            public byte[] Content { get; set; }
        }

        public class MemoryFileStream : Stream
        {
            private readonly MemoryFile _file;

            public MemoryFileStream(MemoryFile file)
            {
                _file = file;
            }

            public byte[] Content
            {
                get => _file.Content;
                set => _file.Content = value;
            }

            public override bool CanRead => true;

            public override bool CanSeek => true;

            public override bool CanWrite => true;

            public override long Length => _file.Content.Length;

            private long _position;

            public override long Position
            {
                get => _position;
                set
                {
                    if (value < 0 || value > int.MaxValue)
                        throw new ArgumentOutOfRangeException(nameof(value));
                    _position = value;
                }
            }

            public override void Flush()
            {
            }

            public override long Seek(long offset, SeekOrigin origin)
            {
                long start;
                switch (origin)
                {
                    case SeekOrigin.Begin: start = 0; break;
                    case SeekOrigin.Current: start = Position; break;
                    case SeekOrigin.End: start = Length; break;
                    default: throw new ArgumentException("Invalid seek origin.", nameof(origin));
                }

                if (offset < -start) throw new IOException("Cannot seek before the beginning of the stream.");
                if (offset > int.MaxValue - start) throw new ArgumentOutOfRangeException(nameof(offset));
                return Position = start + offset;
            }

            public override void SetLength(long value)
            {
                if (value < 0 || value > int.MaxValue)
                    throw new ArgumentOutOfRangeException(nameof(value));
                if (value != Length)
                {
                    var newContent = new byte[(int)value];
                    Buffer.BlockCopy(Content, 0, newContent, 0, (int)Math.Min(value, Length));
                    Content = newContent;
                }
                if (Position > value) Position = value;
            }

            public override int Read(byte[] buffer, int offset, int count)
            {
                CheckBufferArguments(buffer, offset, count);
                if (count == 0 || Position >= Length) return 0;
                var available = (int)Math.Min(count, Length - Position);
                Buffer.BlockCopy(Content, (int)Position, buffer, offset, available);
                Position += available;
                return available;
            }

            public override void Write(byte[] buffer, int offset, int count)
            {
                CheckBufferArguments(buffer, offset, count);
                var end = Position + count;
                if (end > int.MaxValue) throw new IOException("The stream is too large.");
                if (end > Length) SetLength(end);
                Buffer.BlockCopy(buffer, offset, Content, (int)Position, count);
                Position = end;
            }

            private static void CheckBufferArguments(byte[] buffer, int offset, int count)
            {
                if (buffer == null) throw new ArgumentNullException(nameof(buffer));
                if (offset < 0) throw new ArgumentOutOfRangeException(nameof(offset));
                if (count < 0) throw new ArgumentOutOfRangeException(nameof(count));
                if (buffer.Length - offset < count)
                    throw new ArgumentException("Offset and count exceed the buffer length.");
            }
        }
    }
}