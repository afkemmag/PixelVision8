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
using System.Linq;

namespace PixelVision8.Workspace
{
    public class PhysicalFileSystem : IFileSystem
    {
        private static readonly bool IsWindows = Path.DirectorySeparatorChar == '\\';
        private static readonly char[] InvalidFileNameChars = Path.GetInvalidFileNameChars();
        private static readonly StringComparison PathComparison = IsWindows
            ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

        public ICollection<WorkspacePath> GetEntities(WorkspacePath path)
        {
            var physicalPath = GetPhysicalPath(path);
            return Directory.EnumerateDirectories(physicalPath).Where(IsVisible).Select(GetVirtualDirectoryPath)
                .Concat(Directory.EnumerateFiles(physicalPath).Where(IsVisible).Select(GetVirtualFilePath)).ToArray();
        }

        public bool Exists(WorkspacePath path)
        {
            return path.IsFile
                ? File.Exists(GetPhysicalPath(path))
                : Directory.Exists(GetPhysicalPath(path));
        }

        public Stream CreateFile(WorkspacePath path)
        {
            if (!path.IsFile) throw new ArgumentException("The specified path is not a file.", "path");

            return File.Create(GetPhysicalPath(path));
        }

        public Stream OpenFile(WorkspacePath path, FileAccess access)
        {
            if (!path.IsFile) throw new ArgumentException("The specified path is not a file.", "path");

            return File.Open(GetPhysicalPath(path), FileMode.Open, access);
        }

        internal void ReplaceFileContents(WorkspacePath path, byte[] bytes)
        {
            if (!path.IsFile) throw new ArgumentException("The specified path is not a file.", nameof(path));

            var destination = GetPhysicalPath(path);
            var stagedFile = Path.Combine(Path.GetDirectoryName(destination), ".pv8-save-" + Guid.NewGuid().ToString("N") + ".tmp");
            var staged = false;
            try
            {
                using (var stream = new FileStream(stagedFile, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    staged = true;
                    stream.Write(bytes, 0, bytes.Length);
                    stream.Flush(true);
                }

                if (File.Exists(destination)) File.Replace(stagedFile, destination, null);
                else File.Move(stagedFile, destination);
                staged = false;
            }
            finally
            {
                if (staged)
                {
                    // Cleanup must not hide the original write or replacement error.
                    try { File.Delete(stagedFile); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            }
        }

        public void CreateDirectory(WorkspacePath path)
        {
            if (!path.IsDirectory) throw new ArgumentException("The specified path is not a directory.", "path");

            Directory.CreateDirectory(GetPhysicalPath(path));
        }

        public void Delete(WorkspacePath path)
        {
            if (path.IsRoot) throw new ArgumentException("The mount root cannot be deleted.", nameof(path));
            if (path.IsFile)
                File.Delete(GetPhysicalPath(path));
            else
                Directory.Delete(GetPhysicalPath(path), true);
        }

        public void Dispose()
        {
        }

        #region Internals

        public string PhysicalRoot { get; }

        public PhysicalFileSystem(string physicalRoot)
        {
            physicalRoot = Path.GetFullPath(physicalRoot);

            if (physicalRoot[physicalRoot.Length - 1] != Path.DirectorySeparatorChar)
                physicalRoot = physicalRoot + Path.DirectorySeparatorChar;

            PhysicalRoot = physicalRoot;
        }

        public string GetPhysicalPath(WorkspacePath path)
        {
            if (path.IsRoot) return PhysicalRoot;

            var relative = path.Path.Substring(1);
            var segments = (path.IsDirectory ? relative.Substring(0, relative.Length - 1) : relative)
                .Split(WorkspacePath.DirectorySeparator);
            if (segments.Any(segment => !IsSafeSegment(segment)))
                throw new ArgumentException("The workspace path contains an invalid name.", nameof(path));

            var resolved = Path.GetFullPath(Path.Combine(PhysicalRoot,
                relative.Replace(WorkspacePath.DirectorySeparator, Path.DirectorySeparatorChar)));
            if (!resolved.StartsWith(PhysicalRoot, PathComparison))
                throw new ArgumentException("The workspace path is outside the mount root.", nameof(path));

            // The root is selected by the host; project files must not redirect walks beneath it.
            var current = PhysicalRoot;
            foreach (var segment in segments)
            {
                current = Path.Combine(current, segment);
                try
                {
                    if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                        throw new UnauthorizedAccessException("Links inside a workspace mount are not supported.");
                }
                catch (FileNotFoundException) { break; }
                catch (DirectoryNotFoundException) { break; }
            }
            return resolved;
        }

        private static bool IsVisible(string path)
        {
            if (!IsSafeSegment(Path.GetFileName(path))) return false;
            try { return (File.GetAttributes(path) & FileAttributes.ReparsePoint) == 0; }
            catch (FileNotFoundException) { return false; }
            catch (DirectoryNotFoundException) { return false; }
        }

        internal static bool IsSafeSegment(string name, bool portable = false)
        {
            if (string.IsNullOrEmpty(name) || name == "." || name == ".." ||
                name.IndexOfAny(InvalidFileNameChars) >= 0 || name.Contains("/") || name.Contains("\\"))
                return false;
            if (!IsWindows && !portable) return true;

            if (name.Any(c => c < ' ' || "<>:\"|?*".IndexOf(c) >= 0)) return false;
            if (name.EndsWith(" ", StringComparison.Ordinal) || name.EndsWith(".", StringComparison.Ordinal)) return false;
            var stem = name.Split('.')[0].TrimEnd(' ').ToUpperInvariant();
            if (stem == "CON" || stem == "PRN" || stem == "AUX" || stem == "NUL" ||
                stem == "CONIN$" || stem == "CONOUT$") return false;
            return !(stem.Length == 4 && "123456789¹²³".IndexOf(stem[3]) >= 0 &&
                (stem.StartsWith("COM", StringComparison.Ordinal) || stem.StartsWith("LPT", StringComparison.Ordinal)));
        }

        public WorkspacePath GetVirtualFilePath(string physicalPath)
        {
            physicalPath = Path.GetFullPath(physicalPath);
            if (!physicalPath.StartsWith(PhysicalRoot, PathComparison) || physicalPath.Length == PhysicalRoot.Length)
                throw new ArgumentException("The specified path is not member of the PhysicalRoot.", "physicalPath");

            var virtualPath = WorkspacePath.DirectorySeparator + physicalPath.Remove(0, PhysicalRoot.Length)
                .Replace(Path.DirectorySeparatorChar, WorkspacePath.DirectorySeparator);
            var path = WorkspacePath.Parse(virtualPath);
            GetPhysicalPath(path);
            return path;
        }

        public WorkspacePath GetVirtualDirectoryPath(string physicalPath)
        {
            physicalPath = Path.GetFullPath(physicalPath);
            if (!physicalPath.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal))
                physicalPath += Path.DirectorySeparatorChar;
            if (!physicalPath.StartsWith(PhysicalRoot, PathComparison))
                throw new ArgumentException("The specified path is not member of the PhysicalRoot.", "physicalPath");

            var virtualPath = WorkspacePath.DirectorySeparator + physicalPath.Remove(0, PhysicalRoot.Length)
                .Replace(Path.DirectorySeparatorChar, WorkspacePath.DirectorySeparator);
            if (virtualPath[virtualPath.Length - 1] != WorkspacePath.DirectorySeparator)
                virtualPath += WorkspacePath.DirectorySeparator;

            var path = WorkspacePath.Parse(virtualPath);
            GetPhysicalPath(path);
            return path;
        }

        #endregion
    }
}