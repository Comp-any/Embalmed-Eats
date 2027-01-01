-- Where preserved food may stand: in a meal bowl, on shelves, on the ground.

local MEAT = "game:redmeat-raw"
local function preservation() return class("EmbalmedEats.Core.Preservation") end
local function slot(of) return class("DummySlot").__new(of) end

local function stack_of(item, method)
  local it = class("ItemStack").__new(item, 1)
  if method then preservation().Apply(it, method) end
  return it
end

local function meat_there()
  local there = c.Item(MEAT) ~= nil
  check("there is an item " .. MEAT, there)
  return there
end

-- Every item that counts as food
local function foods()
  local all, items, food = {}, world.Items, preservation()
  for i = 0, items.Count - 1 do
    local item = items[i]
    if item ~= nil and item.Code ~= nil and not item.IsMissing and food.IsPreservableCollectible(item) then all[#all + 1] = item end
  end
  return all
end

local function some(codes) return #codes .. ": " .. table.concat(codes, ", ", 1, math.min(#codes, 10)) end

-- The game's meal bowl with the smallest code, so that it is the same one on every computer
local function meal_block()
  local best, best_code
  for i = 0, world.Blocks.Count - 1 do
    local b = world.Blocks[i]
    if b ~= nil and b.Class == "BlockMeal" and b.Code ~= nil and not b.IsMissing then
      local its = code(b)
      if best == nil or its < best_code then best, best_code = b, its end
    end
  end
  return best
end

test("decoration: a meal bowl is preserved through what is in it", function()
  if not meat_there() then return end
  local meal = meal_block()
  check("the game has a meal bowl", meal ~= nil)
  if meal == nil then return end
  local bowl = stack_of(meal)
  meal.SetContents(nil, bowl, { stack(MEAT) }, 1)
  check("a filled bowl can be preserved", preservation().CanPreserve(bowl))
  preservation().Apply(bowl, "formaldehyde")
  -- Without its own mark only what is in it can tell
  bowl.Attributes.RemoveAttribute(preservation().AttrKey)
  check("it counts as preserved by what is in it", preservation().IsPreserved(bowl))
  check("it no longer rots", meal.UpdateAndGetTransitionStates(world, slot(bowl)) == nil)
end)

test("decoration: shelves take preserved food they refuse fresh", function()
  local shelf = class("BlockEntityShelf")
  local tried, refused = 0, {}
  for _, item in ipairs(foods()) do
    if shelf.GetShelvableLayout(stack_of(item)) == nil then
      tried = tried + 1
      if shelf.GetShelvableLayout(stack_of(item, "wax")) == nil then refused[#refused + 1] = code(item) end
    end
  end
  check("there is food that shelves refuse fresh", tried > 0)
  check("none of it is refused when preserved", #refused == 0, some(refused))
end)

test("decoration: all preserved food can go on the ground", function()
  local ground = class("EmbalmedEats.Decoration.GroundStorageSupport")
  check("the setting for it is on", preservation().Config.AllowOnGround)
  local all, refused = foods(), {}
  for _, item in ipairs(all) do
    if not ground.CanGoOnGround(stack_of(item, "wax")) then refused[#refused + 1] = code(item) end
  end
  check("there is food", #all > 0)
  check("no preserved food is kept off the ground", #refused == 0, some(refused))
end)

test("decoration: food the game allows on the ground stays as it was", function()
  if not meat_there() then return end
  local ground, meat = class("EmbalmedEats.Decoration.GroundStorageSupport"), c.Item(MEAT)
  check("raw meat got no second setup", not ground.IsAddedFor(meat))
  check("fresh raw meat can go on the ground", ground.CanGoOnGround(stack_of(meat)))
  check("preserved raw meat can go on the ground", ground.CanGoOnGround(stack_of(meat, "wax")))
end)

test("decoration: other food only goes on the ground preserved", function()
  local ground, patches = class("EmbalmedEats.Decoration.GroundStorageSupport"), class("EmbalmedEats.Patches.GroundStoragePatches")
  local added, its
  for _, item in ipairs(foods()) do
    if ground.IsAddedFor(item) and (added == nil or code(item) < its) then added, its = item, code(item) end
  end
  check("some food got its place on the ground from us (cheese, butter and others)", added ~= nil)
  if added == nil then return end

  local fresh, preserved = stack_of(added), stack_of(added, "resin")
  check("fresh " .. its .. " still can't go on the ground", not ground.CanGoOnGround(fresh))
  check("preserved " .. its .. " can", ground.CanGoOnGround(preserved))
  check("placing it fresh is stopped", not patches.InteractPrefix(slot(fresh)))
  check("placing it preserved is let through", patches.InteractPrefix(slot(preserved)))

  local way
  for i = 0, added.CollectibleBehaviors.Length - 1 do
    if way == nil and ground.IsAdded(added.CollectibleBehaviors[i]) then way = added.CollectibleBehaviors[i] end
  end
  check("its ground storage is found", way ~= nil)
  if way == nil then return end
  local layout = get(way, "StorageProps.Layout")
  check("four fit in a block", tostring(layout) == "Quadrants", tostring(layout))
  local function hints(of)
    local help = way.GetHeldInteractionHelp(slot(of), class("EnumHandling").PassThrough)
    return help ~= nil and help.Length or 0
  end
  check("fresh it shows no hint to place it", hints(fresh) == 0, hints(fresh))
  check("preserved it shows one", hints(preserved) > 0)
end)
