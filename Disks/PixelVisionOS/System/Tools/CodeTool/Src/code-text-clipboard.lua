--[[
	Pixel Vision 8 - Code Tool clipboard
	Copyright (C) 2017, Pixel Vision 8 (http://pixelvision8.com)
	Created by Jesse Freeman (@jessefreeman)

	Cut, copy and paste for the text editor. Based on the
	TextEditorCopyText/CutText/PasteText implementation that v1.0.18
	left commented out in pixel-vision-ui-text-editor-v3.lua; the menu
	items pointed at handlers that were never defined.
]]--

function TextTool:SelectedText()

  local data = self.inputAreaData
  local sxs, sys, sxe, sye = editorUI:TextEditorGetOrderedSelect(data)

  if not sxs then
    return nil
  end

  local lines = {}

  for lnum = sys, sye do
    local line = data.buffer[lnum]

    if lnum == sys and lnum == sye then
      line = line:sub(sxs, sxe)
    elseif lnum == sys then
      line = line:sub(sxs, - 1)
    elseif lnum == sye then
      line = line:sub(1, sxe)
    end

    table.insert(lines, line)
  end

  return table.concat(lines, "\n")

end

function TextTool:OnCopyText()

  local text = self:SelectedText()

  if text == nil or text == "" then
    pixelVisionOS:DisplayMessage("Select some text to copy.", 3)
    return
  end

  SetClipboardText(text)
  pixelVisionOS:EnableMenuItemByName("Paste", true)
  pixelVisionOS:DisplayMessage("Copied " .. #text .. " characters.", 3)

end

function TextTool:OnCutText()

  local data = self.inputAreaData

  if not data.sxs then
    pixelVisionOS:DisplayMessage("Select some text to cut.", 3)
    return
  end

  self:OnCopyText()

  editorUI:TextEditorBeginUndoable(data)
  editorUI:TextEditorDeleteSelection(data)
  editorUI:TextEditorEndUndoable(data)
  editorUI:TextEditorInvalidateText(data)

end

function TextTool:OnPasteText()

  local text = GetClipboardText()

  if text == nil or text == "" then
    return
  end

  local data = self.inputAreaData

  editorUI:TextEditorBeginUndoable(data)

  if data.sxs then
    editorUI:TextEditorDeleteSelection(data)
  end

  -- Tabs break the fixed-width layout
  text = text:gsub("\r\n", "\n"):gsub("\r", "\n"):gsub("\t", " ")

  local firstLine = true
  -- '([^\n]*)\n' instead of the lazy '(.-)\n': MoonSharp's matcher never gives back
  -- match depth (limit 200), so '.-' failed with "pattern too complex" on lines of
  -- 99+ characters. The greedy class stops at the newline without backtracking.
  for line in string.gmatch(text .. "\n", "([^\n]*)\n") do
    if not firstLine then
      editorUI:TextEditorInsertNewLine(data)
      -- Enter auto-indents; pasted lines already carry their own indentation.
      -- Remove only the prefix inserted by Enter, preserving the original suffix.
      data.buffer[data.cy] = data.buffer[data.cy]:sub(data.cx)
      data.cx = 1
    else
      firstLine = false
    end
    editorUI:TextEditorTextInput(data, line)
  end

  if editorUI:TextEditorCheckPosition(data) then
    editorUI:TextEditorDrawBuffer(data)
  else
    editorUI:TextEditorDrawLine(data)
  end

  editorUI:TextEditorEndUndoable(data)
  editorUI:TextEditorInvalidateText(data)

end
