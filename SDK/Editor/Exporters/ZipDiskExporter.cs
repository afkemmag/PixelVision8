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
// Jesse Freeman - @JesseFreeman
// Christina-Antoinette Neofotistou @CastPixel
// Christer Kaitila - @McFunkypants
// Pedro Medeiros - @saint11
// Shawn Rakowski - @shwany
//

using PixelVision8.Workspace;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PixelVision8.Runner;
using PixelVision8.Runner.Exporters;

namespace PixelVision8.Editor
{
    /// <summary>
    ///     Writes a mounted .pv8/.zip disk back to its file. Disks that were not changed since they were
    ///     mounted (or last saved) are left alone. The new archive is written to a temporary file next to
    ///     the disk and then swapped in, so a failure (read-only or locked file, full disk) never throws
    ///     and never damages the original; the reason is reported in Response.
    /// </summary>
    public class ZipDiskExporter : AbstractExporter
    {
        protected ZipExporter zipExporter;
        private WorkspacePath diskPath;
        private string physicalPath;
        private string physicalTempPath;
        private ZipFileSystem zipFileSystem;
        private WorkspaceService workspaceService;

        public ZipDiskExporter(string fileName, WorkspaceService workspaceService) : base(fileName)
        {
            diskPath = WorkspacePath.Parse(fileName);
            this.workspaceService = workspaceService;
            this.FileLoadHelper = new WorkspaceFileLoadHelper(this.workspaceService);
        }

        public override void CalculateSteps()
        {
            base.CalculateSteps();

            if (workspaceService.Exists(diskPath))
            {
                zipFileSystem = workspaceService.Get(diskPath).Value as ZipFileSystem;

                if (zipFileSystem == null || zipFileSystem.PhysicalRoot == null)
                {
                    return;
                }

                // Nothing to save; rewriting would only touch the file (and fail on read-only disks)
                if (!zipFileSystem.Changed)
                {
                    Response["success"] = true;
                    return;
                }

                // Get the physical path
                physicalPath = zipFileSystem.PhysicalRoot;
                physicalTempPath = zipFileSystem.PhysicalRoot + ".tmp";

                // Get all the files
                var srcFiles = zipFileSystem.GetEntitiesRecursive(WorkspacePath.Root).ToArray();

                // Convert files into the correct format: src/dest path
                var files = new Dictionary<WorkspacePath, WorkspacePath>();
                foreach (var file in srcFiles)
                {
                    files.Add(diskPath.AppendPath(file), file);
                }

                // Create the  zip exporter
                zipExporter = new ZipExporter(diskPath.Path, FileLoadHelper, files);

                // Calculate all the zip steps
                zipExporter.CalculateSteps();

                for (int i = 0; i < zipExporter.TotalSteps; i++)
                {
                    Steps.Add(NextZipStep);
                }

                // Save the disk
                Steps.Add(SaveDisk);
            }
        }

        private void NextZipStep()
        {
            zipExporter.NextStep();

            // Update response from zip exporter
            Response["success"] = zipExporter.Response["success"];
            Response["message"] = zipExporter.Response["message"];

            StepCompleted();
        }

        private void SaveDisk()
        {
            try
            {
                if (!(zipExporter.Response["success"] is bool ok && ok) || zipExporter.Bytes == null)
                    throw new IOException(zipExporter.Response.TryGetValue("error", out var error)
                        ? error as string
                        : "The disk could not be zipped.");

                // A temp file left by an earlier failed save is replaced
                DeleteTempFile();

                File.WriteAllBytes(physicalTempPath, zipExporter.Bytes);

                // Swap the new archive in; this fails without touching the original if it is read-only or in use
                File.Move(physicalTempPath, physicalPath, true);

                zipFileSystem.Changed = false;

                Response["success"] = true;
            }
            catch (Exception e)
            {
                Response["success"] = false;
                Response["message"] = "Couldn't save the disk '" + physicalPath + "': " + e.Message;

                try
                {
                    DeleteTempFile();
                }
                catch
                {
                    // The original disk is untouched; a stray temp file is replaced on the next save
                }
            }

            StepCompleted();
        }

        private void DeleteTempFile()
        {
            if (!File.Exists(physicalTempPath)) return;

            File.SetAttributes(physicalTempPath, FileAttributes.Normal);
            File.Delete(physicalTempPath);
        }

        public override void Dispose()
        {
            base.Dispose();
            zipExporter?.Dispose();
        }
    }
}
