-- The handbook: preserved food opens our guide and gets no pages of its own.

local MEAT = "game:redmeat-raw"
local function preservation() return class("EmbalmedEats.Core.Preservation") end

local function meat_there()
  local there = c.Item(MEAT) ~= nil
  check("there is an item " .. MEAT, there)
  return there
end

local function preserved(of, method)
  preservation().Apply(of, method)
  return of
end

test("handbook: preserved food opens the guide", function()
  if not meat_there() then return end
  local function page(of) return class("GuiHandbookItemStackPage").PageCodeForStack(of) end
  local guide = class("EmbalmedEats.Patches.HandbookPatches").GuidePageCode
  check("preserved meat opens the guide", page(preserved(stack(MEAT), "wax")) == guide, page(preserved(stack(MEAT), "wax")))
  check("fresh meat doesn't", page(stack(MEAT)) ~= guide)

  -- The game's meal bowl with the smallest code, so that it is the same one on every computer
  local meal, its
  for i = 0, world.Blocks.Count - 1 do
    local b = world.Blocks[i]
    if b ~= nil and b.Class == "BlockMeal" and b.Code ~= nil and not b.IsMissing and (meal == nil or code(b) < its) then meal, its = b, code(b) end
  end
  check("the game has a meal bowl", meal ~= nil)
  if meal == nil then return end
  local bowl = class("ItemStack").__new(meal, 1)
  meal.SetContents(nil, bowl, { stack(MEAT) }, 1)
  local opens = meal.HandbookPageCodeForStack(world, preserved(bowl, "formaldehyde"))
  check("a preserved meal opens the guide", opens == guide, opens)
end)

test("handbook: preserved copies get no pages", function()
  if not meat_there() then return end
  -- Lua can't make a list of the game's stacks; this one is made anew at each asking, so it may be emptied
  local list = c.Item(MEAT).GetHandBookStacks(nil)
  check("there is a list to try it with", list ~= nil)
  if list == nil then return end
  local fresh = stack(MEAT)
  list.Clear()
  list.Add(fresh)
  list.Add(preserved(stack(MEAT), "wax"))
  check("a fresh and a preserved stack are in the list", list.Count == 2, list.Count)
  class("EmbalmedEats.Patches.HandbookPatches").HandbookStacksPostfix(list)
  check("one is left", list.Count == 1, list.Count)
  check("it is the fresh one", list.Count > 0 and list[0] == fresh)
end)

test("handbook: the guide is there, with its text", function()
  local guide = c.Sapi.Assets.TryGet(class("AssetLocation").__new("embalmedeats", "config/handbook/embalmedeats-guide.json"))
  check("the guide's file is there", guide ~= nil)
  if guide ~= nil then
    local its = class("Vintagestory.API.Datastructures.JsonObject").FromJson(guide.ToText())["pageCode"].AsString()
    check("its page code is the one we open", its == class("EmbalmedEats.Patches.HandbookPatches").GuidePageCode, its)
  end
  check("its text is there", class("Lang").HasTranslation("embalmedeats:handbook-guide-text"))
end)
