-- The mod's commands, typed as the server's console types them, and beside Vintage Doctor the doctor's pages with what Embalmed Eats gives them.

local function typed(command)
  local said = class("EmbalmedEats.Tests.Said").To(c.Sapi, command)
  wait_until(command .. " answers", 60, function() return said.Done end)
  return said
end

local function has(said, text) return string.find(said.Text, text, 1, true) ~= nil end

test("command: help lists every command", function()
  for _, command in ipairs({ "/embalmedeats help", "/embalmedeats" }) do
    local said = typed(command)
    check(command .. " begins with the title", string.sub(said.Text, 1, #"Embalmed Eats commands:") == "Embalmed Eats commands:", said.Text)
    check(command .. " has all its texts", said.Missing == nil, said.Missing)
    for _, sub in ipairs({ "help", "preserve", "unpreserve", "toxicity", "cure", "info", "check", "fix" }) do
      check(command .. " lists " .. sub, has(said, "/embalmedeats " .. sub), said.Text)
    end
  end
  local player_help = class("EmbalmedEats.Commands").HelpText(nil)
  check("the help for nobody in particular begins with the title", string.find(player_help, class("Lang").Get("embalmedeats:help-title"), 1, true) == 1, player_help)
end)

test("command: check prints what passed", function()
  local said = typed("/embalmedeats check")
  check("it prints a check that passed", has(said, "[ok] "), said.Text)
  check("it has all its texts", said.Missing == nil, said.Missing)
  -- Chat and the console are drawn by the game, whose font may have no ticks, arrows or warning signs
  for name, mark in pairs({ tick = "\u{2713}", warning = "\u{26A0}", cross = "\u{2716}", arrow = "\u{2192}" }) do
    check("no " .. name .. " in it, which the game can't draw everywhere", not has(said, mark), said.Text)
  end
end)

-- These pages are only there in the round beside Vintage Doctor; smoke.sh fails by itself when that round has no doctor.
local pages = {
  { "/doctor", "the check-up has Embalmed Eats' cards", "of its changes to the game are in place" },
  { "/doctor", "the check-up offers our question", "Something is wrong with preserved food" },
  { "/doctor embalmedeats", "it is our page", "What counts as food" },
  { "/doctor embalmedeats item game:redmeat-raw", "it is the item's rules", "Feeds you:" },
  { "/doctor mod embalmedeats", "the mod's page has our cards", "Embalmed Eats: It can preserve" },
  { "/doctor item game:redmeat-raw", "the item page has our card", "Can be preserved" },
  { "/doctor item game:rot", "rot's item page says why not", "Can't be preserved" },
  { "/doctor fix bus:embalmedeats:cure all", "a fix through the doctor works", "Cured" },
}

test("doctor installed: its pages show what Embalmed Eats gives them", function()
  if not c.Sapi.ModLoader:IsModEnabled("vintagedoctor") then
    note("no Vintage Doctor in this round: its pages are looked at in the other one")
    check("without the doctor there is no /doctor", c.Sapi.ChatCommands:Get("doctor") == nil)
    return
  end
  local seen = {}
  for _, page in ipairs(pages) do
    local command, what, text = page[1], page[2], page[3]
    seen[command] = seen[command] or typed(command)
    check(command .. ": " .. what, has(seen[command], text), seen[command].Text)
  end
  for _, command in ipairs({ "/doctor api", "/doctor log embalmedeats" }) do seen[command] = typed(command) end
  for command, said in pairs(seen) do check(command .. " has all our texts", said.Missing == nil, said.Missing) end
  check("no generated recipe has another recipe's ingredients", not has(seen["/doctor"], "(Embalmed Eats, grid/"), seen["/doctor"].Text)
end)
