-- What eating preserved food does: which stage comes at which level, and how the level goes down with time.

local function toxicity() return class("EmbalmedEats.Toxicity.ToxicitySystem") end

test("toxicity: it goes from vomiting to lethal", function()
  local stages = class("EmbalmedEats.Core.Preservation").Config.ToxicityStages
  check("nothing happens below the first stage", toxicity().StageFor(0.5, stages) == nil)
  local first, last = toxicity().StageFor(1, stages), toxicity().StageFor(99, stages)
  check("there is a first stage", first ~= nil)
  check("there is a last stage", last ~= nil)
  if first == nil or last == nil then return end
  check("the first stage doesn't poison", first.PoisonDamage <= 0, first.PoisonDamage)
  check("the first stage is vomiting", first.SatietyLossPercent > 0, first.SatietyLossPercent)
  check("the last stage poisons more", last.PoisonDamage > first.PoisonDamage, last.PoisonDamage)
end)

test("toxicity: it wears off with time", function()
  local after = toxicity().Decay(3, 100, 108, 0.125)
  check("8 hours take one point off", math.abs(after - 2) <= 0.001, after)
  local long_after = toxicity().Decay(1, 100, 1000, 0.125)
  check("it stops at zero", long_after == 0, long_after)
  check("the part that does it is running", toxicity().Instance ~= nil)
end)
