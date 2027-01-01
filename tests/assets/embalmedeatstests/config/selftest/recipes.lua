-- The crafting recipes the mod makes at the start for wax and resin, and that recipes refuse preserved food.

local function item(code)
  local found = c:Item(code)
  check(code .. " is in the game", found ~= nil and not found.IsMissing)
  if found ~= nil and not found.IsMissing then return found end
end

local function generator() return class("EmbalmedEats.Recipes.GridRecipeGenerator") end
local function preservation() return class("EmbalmedEats.Core.Preservation") end
local function new_stack(of) return class("ItemStack").__new(of, 1) end
local function in_slot(s) return class("DummySlot").__new(s) end

local function code_of(ingredient) return ingredient.Code and ingredient.Code:ToString() end

local function method_of(recipe)
  local method = recipe.Attributes and get(recipe, "Attributes[embalmedeatsMethod]")
  return method and method:AsString()
end

-- The mod's recipe that waxes raw meat, or nil with a failed check.
local function wax_recipe()
  local ours = generator().Recipes
  for i = 0, ours.Count - 1 do
    local r = ours[i]
    if r.Output and code_of(r.Output) == "game:redmeat-raw" and method_of(r) == "wax" then
      check("the wax recipe for raw meat knows its ingredients", r.ResolvedIngredients ~= nil)
      return r.ResolvedIngredients and r
    end
  end
  check("there is a wax recipe for raw meat", false, "none of the " .. ours.Count .. " recipes")
end

local function ingredient(recipe, code)
  local all = recipe.ResolvedIngredients
  for i = 0, all.Length - 1 do
    if all[i] and code_of(all[i]) == code then return all[i] end
  end
  check("the recipe takes " .. code, false, "no such ingredient")
end

test("recipes: wax and resin recipes are made", function()
  local cfg, ours, count = preservation().Config, generator().Recipes, { wax = 0, resin = 0 }
  for i = 0, ours.Count - 1 do
    local method = method_of(ours[i])
    if method then count[method] = (count[method] or 0) + 1 end
  end
  check("wax and resin are switched on in the settings", cfg.EnableWaxDipping and cfg.EnableResinLacquer)
  check("there are wax recipes", count.wax > 0, count.wax)
  check("there are resin recipes", count.resin > 0, count.resin)
  local wax = wax_recipe()
  if wax then check("the game has the wax recipe for raw meat", world.GridRecipes:Contains(wax)) end
end)

test("recipes: the game's own cheese waxing is left alone", function()
  -- The grid can offer only one result for one set of ingredients, and the game waxes salted raw cheese with beeswax itself.
  local G = generator()
  local meat, cheese, beeswax = item("game:redmeat-raw"), item("game:rawcheese-salted"), item("game:beeswax")
  if not (meat and cheese and beeswax) then return end
  check("raw meat and beeswax are no other recipe's", G.TakenBy(world, meat, beeswax) == nil)
  local waxing = G.TakenBy(world, cheese, beeswax)
  check("the game's cheese waxing is found", waxing ~= nil)
  if waxing then
    local makes = waxing.Output and waxing.Output.Code and waxing.Output.Code.Path
    check("it makes waxed cheese", makes == "rawcheese-waxed", makes)
  end
  local left_out = false
  for i = 0, G.Skipped.Count - 1 do
    local one = G.Skipped[i]   -- way, food, what preserves it, the other recipe
    if one.Item2 == cheese and one.Item3 == beeswax then left_out = true end
  end
  check("salted raw cheese was left out when the wax recipes were made", left_out, G.Skipped.Count .. " were left out")
end)

-- The ingredients of a recipe of exactly two things, as one text whatever their places. nil for any other recipe.
local function pair(recipe)
  local all, a, b = recipe.ResolvedIngredients, nil, nil
  for i = 0, all.Length - 1 do
    local one = all[i]
    if one then
      if b then return nil end
      if a then b = one else a = one end
    end
  end
  if not b then return nil end
  a, b = tostring(a.Type) .. ":" .. tostring(code_of(a)), tostring(b.Type) .. ":" .. tostring(code_of(b))
  return a < b and a .. "+" .. b or b .. "+" .. a
end

test("recipes: none of ours has another recipe's ingredients", function()
  local all, others, at_recipe, compared = world.GridRecipes, {}, 0, 0
  -- A part at each look: all of them in one go is more than a Lua test may do between waits.
  wait_until("all recipes are looked at", 100, function()
    local stop = math.min(at_recipe + 1000, all.Count)
    for i = at_recipe, stop - 1 do
      local r = all[i]
      if r and r.ResolvedIngredients and r.Enabled and not (r.Name and r.Name.Domain == "embalmedeats") then
        local two = pair(r)
        if two then
          others[two] = others[two] or r
          compared = compared + 1
        end
      end
    end
    at_recipe = stop
    return at_recipe >= all.Count
  end, function() return at_recipe .. " of " .. all.Count end)
  check("the game has other recipes of two things", compared > 0, compared)

  local ours, clashes, unreadable = generator().Recipes, {}, {}
  check("there are recipes of ours to compare", ours.Count > 0, ours.Count)
  for i = 0, ours.Count - 1 do
    local r = ours[i]
    local two = pair(r)
    if not two then unreadable[#unreadable + 1] = show(r.Name)
    elseif others[two] then
      local theirs = others[two]
      clashes[#clashes + 1] = show(r.Name) .. " has the ingredients of " .. show(theirs.Name) .. " (" .. show(theirs.Output and theirs.Output.Code) .. ")"
    end
  end
  check("each of ours is made of two things", #unreadable == 0, table.concat(unreadable, ", ", 1, math.min(#unreadable, 5)))
  check("no other recipe has the same two", #clashes == 0, #clashes .. ": " .. table.concat(clashes, ", ", 1, math.min(#clashes, 5)))
end)

test("recipes: waxing makes a preserved copy of the same food", function()
  local meat, beeswax, recipe = item("game:redmeat-raw"), item("game:beeswax"), wax_recipe()
  if not (meat and beeswax and recipe) then return end
  local food, wax = new_stack(meat), new_stack(beeswax)
  food.Attributes:SetString("embalmedeatsSelfTest", "kept")
  local takes_food, takes_wax = ingredient(recipe, "game:redmeat-raw"), ingredient(recipe, "game:beeswax")
  if not (takes_food and takes_wax) then return end
  check("it takes the meat", takes_food:SatisfiesAsIngredient(food))
  check("it takes the beeswax", takes_wax:SatisfiesAsIngredient(wax))

  local out = in_slot(nil)
  recipe:GenerateOutputStack({ in_slot(food), in_slot(wax) }, out)
  local made = out.Itemstack
  check("it makes something", made ~= nil)
  if not made then return end
  check("it makes the same item", made.Collectible == meat, code(made))
  local method = preservation().GetMethod(made)
  check("what it makes is preserved with wax", method == "wax", method)
  -- Other mods keep things of their own on a stack
  local kept = made.Attributes:GetString("embalmedeatsSelfTest")
  check("what was written on the meat is still on it", kept == "kept", kept)
end)

test("recipes: preserved food is refused", function()
  check("refusing is switched on in the settings", preservation().Config.BlockPreservedFoodInRecipes)
  local meat, grain, recipe = item("game:redmeat-raw"), item("game:grain-spelt"), wax_recipe()
  if not (meat and grain and recipe) then return end
  local takes, preserved = ingredient(recipe, "game:redmeat-raw"), new_stack(meat)
  preservation().Apply(preserved, "formaldehyde")
  if takes then
    check("the recipe takes fresh meat", takes:SatisfiesAsIngredient(new_stack(meat)))
    check("the recipe refuses preserved meat", not takes:SatisfiesAsIngredient(preserved))
  end
  check("preserved meat can't be ground", meat:GetGrindingProperties(world, preserved) == nil)
  -- Meat is never ground, so grain shows that it is the preserving that stops it
  local kept = new_stack(grain)
  preservation().Apply(kept, "formaldehyde")
  check("fresh grain can be ground", grain:GetGrindingProperties(world, new_stack(grain)) ~= nil)
  check("preserved grain can't be ground", grain:GetGrindingProperties(world, kept) == nil)
end)
