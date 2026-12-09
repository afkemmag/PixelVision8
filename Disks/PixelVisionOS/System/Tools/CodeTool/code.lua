--[[
	Pixel Vision 8 - Debug Tool
	Copyright (C) 2021, Pixel Vision 8 (http://pixelvision8.com)
	Created by Jesse Freeman (@jessefreeman)

	Please do not copy and distribute verbatim copies
	of this license document, but modifications without
	distributing is allowed.
]]--

-- Load sprites and libs
-- LoadScript("sb-sprites")
LoadScript("pixel-vision-os-v2")

-- The Code Tool only edits text (info.json editType: txt,json,lua,cs). v1.0.18 branched to a
-- "code-image-tool" for .png files, but that script never shipped and PaintTool owns images.
LoadScript("code-text-tool")

-- Create an global instance of the Pixel Vision OS
_G["pixelVisionOS"] = PixelVisionOS:Init()

local currentTool = nil

function Init()
  --print("Init")

  -- Disable the back key in this tool
  EnableBackKey(false)
  EnableAutoRun(false)

  -- Update background
  BackgroundColor(5)

  -- pixelVisionOS.messageBar.clearColorID = 2

  -- Create new tool instance based on the file extension
  currentTool = CreateTool()

end

function Update(timeDelta)

  pixelVisionOS:Update(timeDelta/ 1000)

end

function Draw()

  RedrawDisplay()

  pixelVisionOS:Draw()
  
  -- TODO should this be registered instead of hard coded?
  currentTool:Draw()

end

function Shutdown()

  currentTool:Shutdown()

end


