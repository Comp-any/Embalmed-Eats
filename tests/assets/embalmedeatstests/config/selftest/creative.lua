-- The creative tabs, one for each way to preserve, and the lists of stacks behind them.

local MEAT = "game:redmeat-raw"
local function preservation() return class("EmbalmedEats.Core.Preservation") end
local function tabs() return class("EmbalmedEats.Decoration.CreativeTabs") end
local function methods() return class("EmbalmedEats.Core.PreservationMethods").All end

local function meat_there()
  local there = c.Item(MEAT) ~= nil
  check("there is an item " .. MEAT, there)
  return there
end

-- Everything that has preserved stacks in the creative tabs
local function foods()
  local found, all, ours = {}, world.Collectibles, tabs()
  for i = 0, all.Count - 1 do
    local it = all[i]
    if it ~= nil and it.Code ~= nil and it.CreativeInventoryStacks ~= nil and get(ours.PreservedEntries(it.CreativeInventoryStacks), "Count") > 0 then found[#found + 1] = it end
  end
  return found
end

local function some(codes) return #codes .. ": " .. table.concat(codes, ", ", 1, math.min(#codes, 10)) end

test("creative: each way to preserve has a tab with a name", function()
  check("there are ways to preserve", methods().Length > 0)
  for i = 0, methods().Length - 1 do
    local tab = tabs().TabFor(methods()[i])
    check("the tab " .. tab .. " has a name", class("Lang").HasTranslation("tabname-" .. tab))
  end
  local order = c.Sapi.Assets.TryGet(class("AssetLocation").__new("game", "config/creativetabs.json"))
  check("the game's list of tabs is there", order ~= nil)
  if order ~= nil then check("our tabs have a place in it", string.find(order.ToText(), "embalmedeats-wax", 1, true) ~= nil) end
end)

test("creative: food is in our tabs and still in its own", function()
  if not meat_there() then return end
  local meat = c.Item(MEAT)
  local lists = meat.CreativeInventoryStacks
  check("raw meat has creative lists", lists ~= nil)
  if lists == nil then return end

  local entries = tabs().PreservedEntries(lists)
  for m = 0, methods().Length - 1 do
    local method, found = methods()[m], false
    for e = 0, get(entries, "Count") - 1 do
      local tab, of = get(entries, "[" .. e .. "].Item1"), get(entries, "[" .. e .. "].Item2")
      if tab == tabs().TabFor(method) and preservation().GetMethod(of) == method and of.Collectible == meat then found = true end
    end
    check("raw meat is in the tab for " .. method, found)
  end

  local normal = false
  for l = 0, lists.Length - 1 do
    local list, ours = lists[l], false
    for t = 0, list.Tabs.Length - 1 do ours = ours or tabs().IsOurTab(list.Tabs[t]) end
    for s = 0, ours and -1 or list.Stacks.Length - 1 do
      local of = list.Stacks[s].ResolvedItemstack
      if of ~= nil and of.Collectible == meat and not preservation().IsPreserved(of) then normal = true end
    end
  end
  check("fresh raw meat is still in its normal tabs", normal)

  local count = #foods()
  check("at least 50 foods are in our tabs", count >= 50, count)
end)

-- Players' games build the same lists with the same code. The server hands out creative items by their position in its list, so any difference gives players the wrong item.
test("creative: building the lists again gives the same", function()
  local all, other = foods(), {}
  for _, food in ipairs(all) do
    if tabs().Signature(food.CreativeInventoryStacks) ~= tabs().Signature(tabs().Build(food, true)) then other[#other + 1] = code(food) end
  end
  check("there is food in our tabs", #all > 0)
  check("no food's list comes out different", #other == 0, some(other))
  if not meat_there() then return end
  -- So it is when the lists reach a player together with the items
  check("lists that have our tabs don't get them twice", tabs().Build(c.Item(MEAT)) == nil)
end)

-- The server's settings may not have reached the player yet when the lists are built
test("creative: the lists don't depend on the settings", function()
  if not meat_there() then return end
  local meat, other = c.Item(MEAT), class("EmbalmedEats.Config.EmbalmedEatsConfig").__new()
  other.NeverPreservable = { "game:*" }
  other.AlwaysPreservable = { "game:*" }
  local has = tabs().Signature(meat.CreativeInventoryStacks)

  -- All tests share the settings: nothing may wait or fail until they are put back
  local saved = preservation().Config
  preservation().Config = other
  preservation().ClearCache()
  local counts = preservation().IsPreservableCollectible(meat)
  local built = tabs().Signature(tabs().Build(meat, true))
  preservation().Config = saved
  preservation().ClearCache()

  check("the other settings were in use", not counts)
  check("raw meat has creative lists", has ~= "")
  check("its lists are the same with other settings", built == has, built)
end)

-- The game's crock and cooking pot ask for these on the server, where there is no client to give (this once crashed a server)
test("creative: the server can ask for a food's handbook stacks", function()
  local all, wrong = foods(), {}
  for _, food in ipairs(all) do
    local stacks = food.GetHandBookStacks(nil)
    for i = 0, stacks ~= nil and stacks.Count - 1 or -1 do
      if preservation().IsPreserved(stacks[i]) then wrong[#wrong + 1] = code(food) break end
    end
  end
  check("there is food in our tabs", #all > 0)
  check("no food gives preserved copies", #wrong == 0, some(wrong))

  if not meat_there() then return end
  local meat, found = c.Item(MEAT), false
  local stacks = meat.GetHandBookStacks(nil)
  for i = 0, stacks ~= nil and stacks.Count - 1 or -1 do found = found or stacks[i].Collectible == meat end
  check("raw meat gives its normal stack", found)
end)
