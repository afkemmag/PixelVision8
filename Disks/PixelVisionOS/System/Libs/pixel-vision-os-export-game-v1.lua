function PixelVisionOS:OnExportGame(srcPath, closeModalCallback)


    self.OnCloseBuildModalCallback = closeModalCallback

    -- local srcPath = self.currentPath
    local destPath = srcPath.AppendDirectory("Builds")
    local infoFile = srcPath.AppendFile("info.json")
    local dataFile = srcPath.AppendFile("data.json")

    if(PathExists(infoFile) == false) then
        SaveText(infoFile, "{\"name\":\""..srcPath.EntityName.."\"}")
    end

    local metaData = ReadJson(infoFile)

    local gameName = (metaData ~= nil and metaData["name"] ~= nil) and metaData["name"] or srcPath.EntityName


    local systemData = PathExists(dataFile) and ReadJson(dataFile) or nil

    local maxSize = 512

    if(systemData ~= nil and systemData["GameChip"]) then

        if(systemData["GameChip"]["maxSize"]) then
            maxSize = systemData["GameChip"]["maxSize"]
        end
    end

    -- Manually create a game disk from the current folder's files, including nested
    -- asset folders (Sprites/, Tilemaps/, ...) but never previous build output.
    local pathOffset = #srcPath.Path
    local buildsPath = destPath.Path

    local gameFiles = {}

    local function addEntities(dirPath)
        local entities = GetEntities(dirPath)
        for i = 1, #entities do
            local entity = entities[i]
            if(entity.IsFile) then
                gameFiles[entity] = NewWorkspacePath(entity.Path:sub(pathOffset))
            elseif(entity.Path ~= buildsPath) then
                addEntities(entity)
            end
        end
    end

    addEntities(srcPath)

    -- Add shared library files

    -- Get all of the shared library paths
    local libPath = SharedLibPaths()

    -- Load libs and split
    local includedLibs = string.split(((metaData ~= nil and metaData["includeLibs"]) or ""), ",")

    local test = dump(libPath)

    for i = 1, #libPath do
        
        local tmpFiles = GetEntities(libPath[i])

        for i = 1, #tmpFiles do
            
            local srcFile = tmpFiles[i]

            if(srcFile.IsFile and srcFile.GetExtension() == ".lua") then

                    if(gameFiles[srcFile] ==nil and table.indexOf(includedLibs, srcFile.EntityNameWithoutExtension) > - 1) then
                    local destFile = NewWorkspacePath("/" .. srcFile.EntityName)
                    gameFiles[srcFile] = destFile
                end
                
            end

        end

    end

    local response = CreateDisk(gameName, gameFiles, destPath, maxSize)

    -- The current engine's CreateDisk only *starts* a background export and returns
    -- {success, status, message, path}; success == false means it never started
    -- (for example another export is still running).
    if(response == nil or response.success ~= true) then

        local buttons =
        {
            {
                name = "modalokbutton",
                action = function(target)
                    target.onParentClose()
                end,
                key = Keys.Enter,
                tooltip = "Press 'enter' to close"
            }
        }

        pixelVisionOS:ShowMessageModal("Build Failed", (response ~= nil and response.message) or "The build could not be started.", 160, buttons)

        return

    end

    -- ReadExportMessage() on completion no longer carries the disk path, so keep it here.
    self.exportDiskPath = response.path

    self.buildingDisk = true

    if(self.progressModal == nil) then
        --
        --   -- Create the model
        self.progressModal = ProgressModal:Init("File Action ")

        -- Open the modal
        pixelVisionOS:OpenModal(self.progressModal)

        pixelVisionOS:RegisterUI({name = "UpdateDiskExport"}, "UpdateDiskExport", self, true)

    end

end

function PixelVisionOS:UpdateDiskExport()

    -- print("UpdateDiskExport")

    if(self.buildingDisk) then

        local total = ReadExportPercent()

        -- print("percent", total)

        if(total >=100) then
            
            -- print("Done")

            self.buildingDisk = false
            
            pixelVisionOS:CloseModal()
            
            local response = ReadExportMessage()

            -- The current engine reports {status, success, message, <Exporter>_success, ...};
            -- the v1.0.18 DiskExporter_* keys are kept as a fallback.
            local success = response.success == true or response.DiskExporter_success == true
            local path = response.DiskExporter_path or self.exportDiskPath
            local message = response.DiskExporter_message

            -- DiskExporter leaves its message empty when the build succeeds
            if(message == "") then
                message = nil
            end

            if(message == nil) then
                if(success == true and path ~= nil) then
                    message = "A new build was created in " .. path .. "."
                else
                    message = response.message or "The build did not finish."
                end
            end

            -- print("response", dump(response))

            self.progressModal = nil

            -- Remove the callback from the UI update loop
            pixelVisionOS:RemoveUI("UpdateDiskExport")

            local quitTool = self.OnCloseBuildModalCallback
            self.OnCloseBuildModalCallback = nil

            -- Only offer to open the build folder when there is a build to show.
            if(success ~= true or path == nil) then

                local buttons =
                {
                    {
                        name = "modalokbutton",
                        action = function(target)
                            target.onParentClose()
                        end,
                        key = Keys.Enter,
                        tooltip = "Press 'enter' to close"
                    }
                }

                pixelVisionOS:ShowMessageModal("Build Failed", message, 160, buttons)

                return

            end

            local buttons = 
            {
                {
                    name = "modalyesbutton",
                    action = function(target)
                        target.onParentClose()
                        -- quitTool lets the calling tool leave through its own quit flow
                        -- (for example InfoTool's unsaved-changes prompt).
                        self:OpenPath(path, quitTool)
                    end,
                    key = Keys.Enter,
                    tooltip = "Press 'enter' to open the build folder"
                },
                {
                    name = "modalnobutton",
                    action = function(target)
                        target.onParentClose()
                    end,
                    key = Keys.Escape,
                    tooltip = "Press 'esc' to not open the build folder"
                }
            }

            pixelVisionOS:ShowMessageModal("Build Complete", message .. " Do you want to go to the new build folder?", 160, buttons)--false,

            --     function()
            --         if(success == true) then
            --             print("Callback action when closing build after success")
            --             -- self:OpenWindow(NewWorkspacePath(path).ParentPath)
                        
            --         end
            --     end
            -- )
        else

            if(self.progressModal ~= nil) then

                local message = "Building new disk.\n\n\nDo not restart or shut down Pixel Vision 8."

                self.progressModal:UpdateMessage(message, total/100)
            end

        end

    end
end