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

using PixelVision8.Runner;
using PixelVision8.Runner.Exporters;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Threading;

namespace PixelVision8.Editor
{
    public abstract class BaseExportService : AbstractService
    {
        protected readonly List<IExporter> exporters = new List<IExporter>();
        protected int currentParserID;
        protected int currentStep;
        protected volatile bool exporting;
        protected BackgroundWorker exportWorker;
        public Dictionary<string, byte[]> files = new Dictionary<string, byte[]>();
        protected volatile Dictionary<string, object> message = new Dictionary<string, object>();
        protected int totalParsers => exporters.Count;
        public int totalSteps;
        public bool completed => currentParserID >= totalParsers;
        protected float percent => totalSteps == 0 ? 0f : currentStep / (float) totalSteps;

        public virtual bool IsExporting() => exporting;

        public virtual int ReadExportPercent()
        {
            // Reaching the end of the exporter steps does not mean the files have been persisted.
            if (exporting) return Math.Min(99, (int)(percent * 100));
            return message.ContainsKey("status") ? 100 : 0;
        }

        public virtual Dictionary<string, object> ReadExportMessage()
        {
            if (exporting) return new Dictionary<string, object> { { "status", "started" } };
            return new Dictionary<string, object>(message);
        }

        public virtual void AddExporter(IExporter exporter)
        {
            EnsureNotExporting();
            exporter.CalculateSteps();
            exporters.Add(exporter);
            totalSteps += exporter.TotalSteps;
        }

        public virtual void StartExport(bool useSteps = true)
        {
            Restart();
            if (!useSteps)
            {
                ExportAll();
                return;
            }

            exportWorker = new BackgroundWorker
            {
                WorkerSupportsCancellation = true,
                WorkerReportsProgress = true
            };
            exportWorker.DoWork += WorkerExportSteps;
            exportWorker.RunWorkerCompleted += WorkerExporterCompleted;
            exporting = true;
            try { exportWorker.RunWorkerAsync(); }
            catch
            {
                exporting = false;
                throw;
            }
        }

        protected virtual void WorkerExportSteps(object sender, DoWorkEventArgs e)
        {
            var worker = (BackgroundWorker)sender;
            for (var i = 0; !completed && i < (long)totalSteps + totalParsers; i++)
            {
                if (worker.CancellationPending)
                {
                    e.Cancel = true;
                    return;
                }
                NextExporter();
                Thread.Sleep(1);
                worker.ReportProgress(ReadExportPercent(), i);
            }
            if (!completed) throw new InvalidOperationException("The export did not finish preparing its files.");
        }

        protected virtual void WorkerExporterCompleted(object sender, RunWorkerCompletedEventArgs e)
        {
            var result = new Dictionary<string, object>();
            try
            {
                if (e?.Error != null) throw e.Error;
                if (e?.Cancelled == true) throw new OperationCanceledException("The export was cancelled.");
                if (!(locator?.GetService(typeof(WorkspaceService).FullName) is WorkspaceService workspaceService))
                    throw new InvalidOperationException("The workspace is unavailable for exporting files.");

                foreach (var exporter in exporters)
                {
                    foreach (var response in exporter.Response)
                        result[exporter.GetType().Name + "_" + response.Key] = response.Value;
                    if (exporter.Response.TryGetValue("error", out var error) && error is string reason && reason.Length > 0)
                        throw new InvalidOperationException(reason);
                    if (exporter.Response.TryGetValue("success", out var success) && success is bool ok && !ok &&
                        exporter.Response.TryGetValue("message", out var detail) && detail is string failure && failure.Length > 0)
                        throw new InvalidOperationException(failure);
                    if (exporter.Bytes != null) files.Add(exporter.fileName, exporter.Bytes);
                }

                workspaceService.SaveExporterFilesOrThrow(files);
                result["status"] = "completed";
                result["success"] = true;
                result["message"] = "Export completed.";
            }
            catch (Exception error)
            {
                foreach (var exporter in exporters)
                    result[exporter.GetType().Name + "_success"] = false;
                result["status"] = "failed";
                result["success"] = false;
                result["message"] = error.Message;
            }
            finally
            {
                files.Clear();
                message = result;
                exporting = false;
            }
        }

        public virtual void ExportAll()
        {
            EnsureNotExporting();
            exporting = true;
            Exception error = null;
            try
            {
                while (!completed) NextExporter();
            }
            catch (Exception exception) { error = exception; }
            WorkerExporterCompleted(null, new RunWorkerCompletedEventArgs(null, error, false));
        }

        public virtual void NextExporter()
        {
            if (completed) return;
            var parser = exporters[currentParserID];
            parser.NextStep();
            currentStep++;
            if (parser.Completed) currentParserID++;
        }

        public virtual void Restart()
        {
            EnsureNotExporting();
            currentParserID = 0;
            currentStep = 0;
            message = new Dictionary<string, object>();
        }

        public virtual void Clear()
        {
            EnsureNotExporting();
            exporters.Clear();
            files.Clear();
            totalSteps = 0;
        }

        private void EnsureNotExporting()
        {
            if (exporting) throw new InvalidOperationException("An export is already in progress.");
        }

        public virtual void Cancel()
        {
            if (exportWorker?.IsBusy == true) exportWorker.CancelAsync();
        }
    }
}
