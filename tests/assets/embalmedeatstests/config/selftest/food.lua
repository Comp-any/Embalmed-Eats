-- Preserved food itself: what counts as food, that it stops rotting and feeding, what it is called, and what it stacks with.

local function preservation() return class("EmbalmedEats.Core.Preservation") end

-- An item by its code. One that isn't there fails a check, and the test ends without an error.
local function item(code)
  local found = c:Item(code)
  check(code .. " is in the game", found ~= nil and not found.IsMissing)
  if found ~= nil and not found.IsMissing then return found end
end

local function new_stack(of, n) return class("ItemStack").__new(of, n or 1) end
local function in_slot(s) return class("DummySlot").__new(s) end

local function preserved_stack(of, method, n)
  local s = new_stack(of, n)
  preservation().Apply(s, method)
  return s
end

local function has(text, part) return string.find(text, part, 1, true) ~= nil end

test("food: the mod's changes to the game are in place", function()
  for _, part in ipairs({ "Transition", "Nutrition", "Eating", "Crafting", "Name", "Barrel", "Display", "GroundStorage", "Handbook" }) do
    local label = class("EmbalmedEats.Patches." .. part .. "Patches").Label
    local count = class("EmbalmedEats.Patches.PatchUtil").CountPatched(label)
    check("some of the " .. label .. " changes are in place", count > 0, count)
  end
end)

test("food: the items the mod needs are loaded", function()
  local barrel = class("EmbalmedEats.Recipes.EmbalmingBarrelRecipe")
  for _, code in ipairs({ "game:redmeat-raw", "game:beeswax", barrel.FormaldehydeCode, barrel.CuringSaltCode }) do item(code) end
end)

test("food: what counts as food", function()
  local P = preservation()
  local meat = item("game:redmeat-raw")
  if meat then check("raw meat does", P.IsPreservableCollectible(meat)) end
  for _, code in ipairs({ "game:beeswax", "game:rot", "game:waterportion" }) do
    local other = item(code)
    if other then check(code .. " doesn't", not P.IsPreservableCollectible(other)) end
  end
  local all, foods = world.Collectibles, 0
  for i = 0, all.Count - 1 do
    if P.IsPreservableCollectible(all[i]) then foods = foods + 1 end
  end
  check("at least 20 foods are found", foods >= 20, foods)
end)

test("food: preserving stops rotting", function()
  local meat = item("game:redmeat-raw")
  if not meat then return end
  local s = new_stack(meat, 3)
  local slot = in_slot(s)
  local before = meat:UpdateAndGetTransitionStates(world, slot)
  check("fresh meat rots", before ~= nil and before.Length > 0)
  check("fresh meat keeps its freshness with it", s.Attributes:HasAttribute("transitionstate"))

  preservation().Apply(s, "wax")
  check("nothing happens to preserved meat with time", meat:UpdateAndGetTransitionStates(world, slot) == nil)
  check("preserved meat doesn't rot", meat:UpdateAndGetTransitionState(world, slot, class("EnumTransitionType").Perish) == nil)
  check("the game needn't look after it", not meat:RequiresTransitionableTicking(world, s))
  check("the old freshness is gone from it", not s.Attributes:HasAttribute("transitionstate"))
  check("it is still the same item, so it looks the same", s.Collectible == meat, code(s))
end)

test("food: preserved food feeds nobody but can be eaten", function()
  -- Not raw meat: that can't be eaten as it is
  local meat = item("game:redmeat-cooked")
  if not meat then return end
  local fresh, preserved = new_stack(meat), preserved_stack(meat, "resin")
  local feeds = meat:GetNutritionProperties(world, fresh, nil)
  check("fresh cooked meat feeds", feeds ~= nil and feeds.Satiety > 0, feeds and feeds.Satiety)
  local left = meat:GetNutritionProperties(world, preserved, nil)
  check("preserved meat can still be eaten", left ~= nil)
  if left then
    check("preserved meat gives no satiety", left.Satiety == 0, left.Satiety)
    check("preserved meat gives no health", left.Health == 0, left.Health)
  end
  local after = meat:GetNutritionProperties(world, fresh, nil)
  check("fresh meat still feeds after that", after ~= nil and after.Satiety > 0, after and after.Satiety)
end)

test("food: names and tooltips of preserved food", function()
  local meat = item("game:redmeat-raw")
  if not meat then return end
  local fresh = new_stack(meat):GetName()
  local methods = class("EmbalmedEats.Core.PreservationMethods").All
  check("there are ways to preserve", methods.Length > 0)
  for i = 0, methods.Length - 1 do
    local method = methods[i]
    local s = preserved_stack(meat, method)
    local name, way, tip = s:GetName(), preservation().MethodName(method), s:GetDescription(world, in_slot(s))
    check(method .. ": the name says so", name ~= fresh, name)
    check(method .. ": the name has its text", not has(name, "embalmedeats:"), name)
    check(method .. ": the way has its text", not has(way, "embalmedeats:"), way)
    check(method .. ": the tooltip has its texts", not has(tip, "embalmedeats:"), tip)
  end
end)

test("food: the mod's items and the stages of poisoning have their texts", function()
  local keys = { "item-formaldehydeportion", "item-curingsalt", "toxicity-mild" }
  local stages = preservation().Config.ToxicityStages
  for i = 0, stages.Length - 1 do keys[#keys + 1] = "toxicity-" .. stages[i].Name end
  for _, key in ipairs(keys) do check(key .. " has a text", class("Lang").HasTranslation("embalmedeats:" .. key)) end
end)

test("food: preserved and fresh food don't stack together", function()
  local meat = item("game:redmeat-raw")
  if not meat then return end
  local ignored = class("GlobalConstants").IgnoredStackAttributes
  local one, two = preserved_stack(meat, "wax"), preserved_stack(meat, "wax")
  check("fresh meat doesn't go onto preserved meat", not new_stack(meat):Equals(world, one, ignored))
  check("two alike preserved ones go together", one:Equals(world, two, ignored))
end)
