-- Preserving food in a barrel: what the barrel makes of food and an agent, and that both agents can be made.

local FORMALDEHYDE, CURING_SALT = "embalmedeats:formaldehydeportion", "embalmedeats:curingsalt"

-- True when the game has all these items. Each that is missing is a failed check.
local function there(...)
  local all = true
  for _, code in ipairs({ ... }) do
    local found = c.Item(code) ~= nil
    check("there is an item " .. code, found)
    all = all and found
  end
  return all
end

local function slot(code, n) return class("DummySlot").__new(stack(code, n)) end
local function recipe_for(slots) return class("EmbalmedEats.Recipes.EmbalmingBarrelRecipe").TryCreate(slots) end
local function config() return class("EmbalmedEats.Core.Preservation").Config end

-- 8 raw meat with an agent: sealed too short, then long enough
local function barrel(agent, amount, method, hours, left)
  local meat = "game:redmeat-raw"
  if not there(meat, agent) then return end
  local food, rest = slot(meat, 8), slot(agent, amount)
  local slots = { food, rest }
  local recipe = recipe_for(slots)
  check("the barrel knows food with this agent", recipe ~= nil)
  if recipe == nil then return end

  check("it is the method " .. method, recipe.Method == method, recipe.Method)
  check("it is sealed for " .. hours .. " hours", math.abs(recipe.SealHours - hours) <= 0.01, recipe.SealHours)
  local output = recipe.RecipeOutput.ResolvedItemStack
  local shown = output ~= nil and output.GetName() or nil
  local plain = stack(meat)
  local name = plain.Collectible.GetHeldItemName(plain)
  check("what the barrel shows has the food's name", shown ~= nil and name ~= "" and string.find(shown, name, 1, true) ~= nil, show(shown) .. ", the food is " .. show(name))

  check("an hour too early it isn't done", not recipe.CraftNow(hours - 1, slots))
  check("an hour later than needed it is done", recipe.CraftNow(hours + 1, slots))
  local now = class("EmbalmedEats.Core.Preservation").GetMethod(food.Itemstack)
  check("the food is preserved that way", now == method, show(now))
  check("there are still 8 of the food", food.Itemstack ~= nil and food.Itemstack.StackSize == 8, show(food))
  local remains = rest.Itemstack ~= nil and rest.Itemstack.StackSize or 0
  check("the right amount of the agent is left", remains == left, remains .. ", not " .. left)
  check("food that is already preserved isn't taken again", recipe_for(slots) == nil)
end

test("barrel: food soaked in formaldehyde is preserved", function()
  local cfg = config()
  barrel(FORMALDEHYDE, 1000, "formaldehyde", cfg.FormaldehydeSealHours, 1000 - math.ceil(8 * cfg.FormaldehydeLitresPerFood * 100))
end)

test("barrel: food cured with salt and lime is preserved", function()
  local cfg = config()
  barrel(CURING_SALT, 64, "saltcure", cfg.SaltCureSealHours, 64 - 8 * cfg.CuringSaltPerFood)
end)

test("barrel: too little formaldehyde is refused", function()
  if not there("game:redmeat-raw", FORMALDEHYDE) then return end
  check("10 portions aren't enough for 8 meat", recipe_for({ slot("game:redmeat-raw", 8), slot(FORMALDEHYDE, 10) }) == nil)
end)

test("barrel: formaldehyde and curing salt can be made", function()
  if not there(FORMALDEHYDE, CURING_SALT) then return end
  local function makes(recipes, item)
    for i = 0, recipes.Count - 1 do
      local output = recipes[i].Output
      local made = output ~= nil and output.ResolvedItemStack or nil
      if made ~= nil and made.Collectible == item then return true end
    end
    return false
  end
  check("a barrel recipe makes formaldehyde", makes(class("ApiAdditions").GetBarrelRecipes(c.Sapi), c.Item(FORMALDEHYDE)))
  check("a grid recipe makes curing salt", makes(world.GridRecipes, c.Item(CURING_SALT)))
end)
