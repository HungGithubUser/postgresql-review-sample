# Measured in this run

3 runs before the patches and 3 runs after.

| Finding | Measure | Before | After | Inside expected bounds |
|---|---|---|---|---|
| F1 | oversold | 10 | 0 | yes |
| F1 | confirmed | 20 | 10 | yes |
| F1 | stockLeft | 9 | 0 | yes |
| F2 | failed | 40 | 0 | yes |
| F2 | seconds | 16.2 to 16.4 | 4.1 to 4.2 | yes |
| F2 | paid | 80 | 120 | yes |
| F3 | sentTwice | 200 | 0 | yes |
| F3 | neverSent | 0 | 0 | yes |
| F4 | medianMs | 130.4 to 213.2 | 1.2 to 4.4 | yes |
| F4 | readsWholeTable | true | false | yes |
| F5a | serviceStops | 3 | 0 | yes |
| F5a | repeatedSends | 18 | 0 | yes |
| F5a | neverSent | 10 | 0 | yes |
| F5b | serviceStops | 1 | 0 | yes |
| F5b | repeatedSends | 20 | 1 | yes |
| F5b | neverSent | 0 | 0 | yes |
| F6 | charged | 10 | 10 | yes |
| F6 | chargedNotPaid | 10 | 0 | yes |

Tests before the patches: 5 passed, 7 failed / 5 passed, 7 failed / 5 passed, 7 failed (expected 5 passed, 7 failed).
Tests after the patches: 12 passed, 0 failed / 12 passed, 0 failed / 12 passed, 0 failed (expected 12 passed, 0 failed).
A failed index build is not recorded as done, and works after the drop: yes.

RESULT: PASS
