let forward = 100
let reverse = 100
let tolerance = 2
precondition(tolerance >= 0)
let delta = forward - reverse
print(abs(delta) <= tolerance ? 0 : delta.signum())
