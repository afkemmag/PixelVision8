--[[
  Pixel Vision 8 - TilemapSize Example
  Copyright (C) 2017, Pixel Vision 8 (http://pixelvision8.com)
  Created by Jesse Freeman (@jessefreeman)

  This project was designed to display some basic instructions when you create
  a new game.  Simply delete the following code and implement your own Init(),
  Update() and Draw() logic.

  Learn more about making Pixel Vision 8 games at
  https://www.pixelvision8.com/getting-started
]]--

function Init()

  -- Example Title
  DrawText("TilemapSize()", 8, 8, DrawMode.TilemapCache, "large", 15)
  DrawText("Lua Example", 8, 16, DrawMode.TilemapCache, "medium", 15, -4)
  
  -- Get the tilemap size and sprite size
  -- TilemapSize() returns the size in pixels, so divide by the sprite size to get tiles
  local mapSize = TilemapSize()
  local tileSize = SpriteSize()
  local columns = mapSize.x / tileSize.x
  local rows = mapSize.y / tileSize.y

  -- Display the tilemap size in tiels and pixels to the screen
  DrawText("Tilemap Size:", 1, 4, DrawMode.Tile, "large", 15)
  DrawText("Tiles " .. columns .. " x " .. rows, 1, 5, DrawMode.Tile, "large", 15)
  DrawText("Total Tiles " .. (columns * rows), 1, 6, DrawMode.Tile, "large", 15)
  DrawText("Pixels " .. mapSize.x .. " x " .. mapSize.y, 1, 7, DrawMode.Tile, "large", 15)

end

function Draw()
  -- Redraw the display
  RedrawDisplay()
end
