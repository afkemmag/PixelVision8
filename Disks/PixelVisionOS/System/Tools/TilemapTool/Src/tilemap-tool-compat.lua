--
-- Pixel Vision OS TilemapTool compatibility helpers
--
-- The TilemapTool and the libraries in this Src folder are the v1.0.0 Pixel Vision OS code. They
-- run on the current engine through these Lua helpers, which stand in for v1.0.0 engine APIs that
-- were removed or changed. They are only loaded by this tool (see pixel-vision-os-v2.lua in this
-- folder), so they do not affect the other OS tools or games.
--

-- Canvas pixels are raw on the current engine: 0 is transparent and palette color N is N + 1.
-- v1.0.0 canvases took palette colors directly (-1 = transparent).
function CanvasColor(color)
  return color < 0 and 0 or color + 1
end

-- v1.0.0 Canvas:SetStroke(pixels, w, h) / SetPattern(pixels, w, h) took palette colors.
function SetCanvasStroke(canvas, color, size)
  canvas:SetStroke(CanvasColor(color), size or 1)
end

function SetCanvasPattern(canvas, pixels, width, height)
  local shifted = {}
  for i = 1, #pixels do
    shifted[i] = CanvasColor(pixels[i])
  end
  canvas:SetPattern(shifted, width, height)
end

-- v1.0.0 Canvas:DrawSquare(x0, y0, x1, y1, fill) used inclusive corners; DrawRectangle takes a size.
function CanvasDrawSquare(canvas, x0, y0, x1, y1, fill)
  canvas:DrawRectangle(math.min(x0, x1), math.min(y0, y1), math.abs(x1 - x0) + 1, math.abs(y1 - y0) + 1, fill)
end

-- v1.0.0 DrawSprites(ids, x, y, width, flipH, flipV, drawMode, colorOffset, ...) drew a grid of
-- sprite ids (ids < 0 are skipped). Tile mode positions are in tiles, every other mode in pixels.
function DrawSprites(ids, x, y, width, flipH, flipV, drawMode, colorOffset)

  if(ids == nil) then
    return
  end

  flipH = flipH == true
  flipV = flipV == true
  drawMode = drawMode or DrawMode.Sprite
  colorOffset = colorOffset or 0
  width = math.max(1, width or 1)

  local total = #ids
  local height = math.ceil(total / width)
  local spriteSize = SpriteSize()
  local stepX = drawMode == DrawMode.Tile and 1 or spriteSize.x
  local stepY = drawMode == DrawMode.Tile and 1 or spriteSize.y

  for i = 1, total do

    local id = ids[i]

    if(id ~= nil and id > -1) then

      local c = (i - 1) % width
      local r = math.floor((i - 1) / width)

      if(flipH) then c = width - 1 - c end
      if(flipV) then r = height - 1 - r end

      DrawSprite(id, x + c * stepX, y + r * stepY, flipH, flipV, drawMode, colorOffset)

    end

  end

end

-- v1.0.0 Canvas:DrawSprites(ids, x, y, width, flipH, flipV, colorOffset)
function CanvasDrawSprites(canvas, ids, x, y, width, flipH, flipV, colorOffset)

  flipH = flipH == true
  flipV = flipV == true
  colorOffset = colorOffset or 0
  width = math.max(1, width or 1)

  local total = #ids
  local height = math.ceil(total / width)
  local spriteSize = SpriteSize()

  for i = 1, total do

    local id = ids[i]

    if(id ~= nil and id > -1) then

      local c = (i - 1) % width
      local r = math.floor((i - 1) / width)

      if(flipH) then c = width - 1 - c end
      if(flipV) then r = height - 1 - r end

      canvas:DrawSprite(id, x + c * spriteSize.x, y + r * spriteSize.y, flipH, flipV, colorOffset)

    end

  end

end

-- Sprite memory is 128 pixels (16 sprites) wide, as it was in v1.0.0.
local gameSpriteColumns = 16

-- v1.0.0 gameEditor:ReadGameSpriteData(id, scaleX, scaleY): the pixels of a scaleX x scaleY block of
-- the game's sprite memory starting at sprite id, as one (scaleX * 8) x (scaleY * 8) pixel array.
-- Pixels are raw (0 = empty), as returned by gameEditor:Sprite().
function ReadGameSpriteData(id, scaleX, scaleY)

  scaleX = scaleX or 1
  scaleY = scaleY or 1

  local spriteSize = gameEditor:SpriteSize()
  local sw = spriteSize.x
  local sh = spriteSize.y
  local blockWidth = scaleX * sw
  local totalSprites = gameEditor:TotalSprites()
  local start = CalculatePosition(id, gameSpriteColumns)
  local pixels = {}

  for r = 0, scaleY - 1 do
    for c = 0, scaleX - 1 do

      local spriteId = CalculateIndex(start.x + c, start.y + r, gameSpriteColumns)
      local data = (spriteId < totalSprites) and gameEditor:Sprite(spriteId) or nil

      for py = 0, sh - 1 do

        local base = (r * sh + py) * blockWidth + c * sw

        for px = 1, sw do
          pixels[base + px] = data ~= nil and data[py * sw + px] or 0
        end

      end

    end
  end

  return pixels

end

-- v1.0.0 gameEditor:FloodFillTilemap(value, column, row, mode, scaleX, scaleY, colorOffset).
-- Fills the 4-connected tiles that match the tile at column, row. Mode 0 paints sprites, repeating
-- the scaleX x scaleY block of sprites that starts at sprite id value (-1 erases); mode 1 paints flag
-- value. colorOffset > -1 also sets each painted tile's color offset in mode 0.
function FloodFillTilemap(value, column, row, mode, scaleX, scaleY, colorOffset)

  mode = mode or 0
  scaleX = math.max(1, scaleX or 1)
  scaleY = math.max(1, scaleY or 1)
  colorOffset = colorOffset or -1

  local size = gameEditor:TilemapSize()
  local columns = size.x
  local rows = size.y

  if(column < 0 or row < 0 or column >= columns or row >= rows) then
    return
  end

  local function read(c, r)
    local tile = gameEditor:Tile(c, r)
    return mode == 0 and tile.spriteId or tile.flag
  end

  local target = read(column, row)

  local spritePos = (mode == 0 and value > -1) and CalculatePosition(value, gameSpriteColumns) or nil

  local visited = {}
  local start = column + row * columns
  local stack = {start}
  visited[start] = true

  while(#stack > 0) do

    local index = table.remove(stack)
    local c = index % columns
    local r = (index - c) / columns

    if(mode == 0) then

      local spriteId = -1

      if(spritePos ~= nil) then
        spriteId = CalculateIndex(spritePos.x + ((c - column) % scaleX), spritePos.y + ((r - row) % scaleY), gameSpriteColumns)
      end

      gameEditor:Tile(c, r, spriteId, colorOffset > -1 and colorOffset or nil)

    else

      gameEditor:Tile(c, r, nil, nil, value)

    end

    local neighbors = {{c - 1, r}, {c + 1, r}, {c, r - 1}, {c, r + 1}}

    for i = 1, 4 do

      local nc = neighbors[i][1]
      local nr = neighbors[i][2]

      if(nc >= 0 and nr >= 0 and nc < columns and nr < rows) then

        local nextIndex = nc + nr * columns

        if(visited[nextIndex] ~= true and read(nc, nr) == target) then
          visited[nextIndex] = true
          table.insert(stack, nextIndex)
        end

      end

    end

  end

end

-- v1.0.0 gameEditor:ResizeToolColorMemory() grew the tool's color memory to 512 entries so game
-- colors could be copied to tool colors 256-511. The engine reserves color slot 0 (Color(n) is slot
-- n + 1) and the display palette texture is 256 entries wide, so 512 slots keep every copied game
-- color on the second palette row; only game color 255 (slot 512) does not fit.
function ResizeToolColorMemory()
  ResizeColorMemory(512, -1)
end

-- v1.0.0 gameEditor:Colors() started at game color 0. The current array starts with the engine's
-- reserved empty slot, so [i] of this table is game color i - 1 again.
function ReadGameColors()

  local colors = gameEditor:Colors()
  local gameColors = {}

  for i = 2, #colors do
    gameColors[i - 1] = colors[i]
  end

  return gameColors

end
