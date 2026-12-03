Feature: A scenario's seeded cards mean the same whatever day it runs
  A card seeded in progress at a fixed instant is in progress for longer than
  Card.staleAfter (14 days) once that many days have passed, and the host
  sends it back to the backlog when it starts (background.feature), on its
  own clock. A feature that seeds a card in progress at a fixed instant pins
  the host's clock with "the host's clock starts at", so that its scenarios
  pass on the day they were written and on every day after.

  Scenario: Every feature that seeds a card in progress pins the host's clock
    When I read the host's feature files
    Then each that seeds a card in progress starts the host's clock at a fixed instant
