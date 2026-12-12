--[[
	Pixel Vision 8 - Draw Tool
	Copyright (C) 2017, Pixel Vision 8 (http://pixelvision8.com)
	Created by Jesse Freeman (@jessefreeman)

	Please do not copy and distribute verbatim copies
	of this license document, but modifications without
	distributing is allowed.
]]--

SaveShortcut = 5

function InfoTool:CreateDropDownMenu()

    -- Find the json editor
    self.textEditorPath = pixelVisionOS:FindEditors()["json"]

   local menuOptions = 
   {
     -- About ID 1
     {name = "About", action = function() pixelVisionOS:ShowAboutModal(self.toolName) end, toolTip = "Learn about PV8."},
     {divider = true},
     {name = "Edit JSON", enabled = self.textEditorPath ~= nil, action = function() self:OnEditJSON() end, toolTip = "Edit the raw info file's json data."}, -- Reset all the values
     {name = "Reset", action = function() self:OnReset() end, key = Keys.R, toolTip = "Revert the installer to its default state."}, -- Reset all the values
     {name = "Save", key = Keys.S, action = function() self:OnSave() end, toolTip = "Save changes."},
     {divider = true}, -- Reset all the values
     {name = "Quit", key = Keys.Q, action = function() self:OnQuit() end, toolTip = "Quit the current game."}, -- Quit the current game
   }

   pixelVisionOS:CreateTitleBarMenu(menuOptions, "See menu options for this tool.")

end

function InfoTool:OnEditJSON()

    if(self.invalid == true) then

    pixelVisionOS:ShowSaveModal("Unsaved Changes", "You have unsaved changes. Do you want to save your work before you edit the raw data file?", 160,
        -- Accept
        function(target)
        self:OnSave()
        self:EditJSON()
        end,
        -- Decline
        function (target)
        self:EditJSON()
        end,
        -- Cancel
        function(target)
        target.onParentClose()
        end
    )

    else
        -- Quit the tool
        self:EditJSON()
    end

end

function InfoTool:EditJSON()

  local metaData = {
      directory = self.rootDirectory,
      file = self.rootDirectory .. "info.json",
  }

  LoadGame(self.textEditorPath, metaData)

end

-- metaData is optional and is handed to the tool being returned to
-- (for example overrideLastPath after a build).
function InfoTool:OnQuit(metaData)

  if(self.invalid == true) then

    pixelVisionOS:ShowSaveModal("Unsaved Changes", "You have unsaved changes. Do you want to save your work before you quit?", 160,
      -- Accept
      function(target)
        self:OnSave()
        QuitCurrentTool(metaData)
      end,
      -- Decline
      function (target)
        -- Quit the tool
        QuitCurrentTool(metaData)
      end,
      -- Cancel
      function(target)
        target.onParentClose()
      end
    )

  else
      -- Quit the tool
      QuitCurrentTool(metaData)
  end

end

function InfoTool:OnReset()

    if(self.invalid ~= true) then
        pixelVisionOS:DisplayMessage("There are no unsaved changes to revert.", 5)
        return
    end

    local buttons =
    {
        {
            name = "modalyesbutton",
            action = function(target)
                target.onParentClose()
                self:RevertToSaved()
            end,
            key = Keys.Enter,
            tooltip = "Press 'enter' to discard your changes"
        },
        {
            name = "modalnobutton",
            action = function(target)
                target.onParentClose()
            end,
            key = Keys.Escape,
            tooltip = "Press 'esc' to keep your changes"
        }
    }

    pixelVisionOS:ShowMessageModal("Reset Changes", "Do you want to discard your unsaved changes and reload the game's 'info.json' file?", 160, buttons)

end

-- Reload info.json from disk and push the saved values back into every panel.
function InfoTool:RevertToSaved()

    if(gameEditor:Load(self.rootDirectory, {SaveFlags.Meta}) ~= true) then
        pixelVisionOS:DisplayMessage("Could not reload the game's 'info.json' file.", 5)
        return
    end

    editorUI:ChangeInputField(self.nameInputData, gameEditor:ReadMetadata("name", "untitled"), false)
    editorUI:ChangeInputArea(self.inputAreaData, gameEditor:ReadMetadata("description", ""), false)

    local includedLibs = string.split(gameEditor:ReadMetadata("includeLibs", ""), ",")
    for i = 1, #self.filePaths do
        self.filePaths[i].selected = table.indexOf(includedLibs, self.filePaths[i].name) > - 1
    end
    self:DrawFileList(self.fileListOffset)

    for i = 1, #self.buildFlagCheckboxes do
        if(self.buildFlagCheckboxes[i].enabled ~= false) then
            editorUI:ToggleButton(self.buildFlagCheckboxes[i], gameEditor:ReadMetadata(self.buildFlagLabels[i]) == "true", false)
        end
    end

    local runnerID = Clamp(table.indexOf(self.runnerTypes, gameEditor:ReadMetadata("runnerType", "lua")), 1, 2)
    self.runnerType = self.runnerTypes[runnerID]
    editorUI:SelectToggleButton(self.runnerToggleGroup, runnerID, false)

    self:ResetDataValidation()

    pixelVisionOS:DisplayMessage("Reverted to the saved 'info.json' values.", 5)

end

function InfoTool:OnSave()

    local flags = {SaveFlags.Meta}

    local includeString = ""

    for i = 1, #self.filePaths do

        local file = self.filePaths[i]

        if(file.selected == true) then
            includeString = includeString .. file.name .. ","
        end

    end

    -- gameEditor:WriteMetadata("clear", tostring(self.cleanCheckboxData.selected))
    
    gameEditor:WriteMetadata("runnerType", self.runnerType)

    gameEditor:WriteMetadata("includeLibs", includeString:sub(1, - 2))

    -- Add the build flags
    for i = 1, #self.buildFlagCheckboxes do
        gameEditor:WriteMetadata(self.buildFlagLabels[i], tostring(self.buildFlagCheckboxes[i].selected))
    end

    gameEditor:Save(self.rootDirectory, flags)

    -- Display that the data was saved and reset invalidation
    pixelVisionOS:DisplayMessage("The game's 'info.json' file has been updated.", 5)

    self:ResetDataValidation()

end
