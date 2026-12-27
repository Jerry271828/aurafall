"""Ten randomized instances per family. Only the browser receives task markup."""

from random import Random
from tasks import Task, cases


def hundred(seed):
    rng = Random(seed)
    result = {}

    def shuffled(items):
        rng.shuffle(items)
        return "".join(items)

    def button(key, label):
        return f'<button id="{key}" data-save="{key}">{label}</button>'

    def pick(goal, title, choices, answer):
        rows = shuffled(
            [
                f'<section>{label}{button(k,"Choose "+k)}</section>'
                for k, label in choices.items()
            ]
        )
        return Task(
            goal,
            f"<h1>{title}</h1>" + rows,
            answer,
            (answer,),
            next(k for k in choices if k != answer),
        )

    def form(goal, body, value):
        if 'id="entry"' not in body:
            body += '<input id="entry">'
        return Task(
            goal,
            body + button("save", "Save"),
            "save:" + value,
            (("entry", value), "save"),
        )

    codes = rng.sample(range(1100, 9999), 10)
    for i, n in enumerate(codes):
        tasks = cases(n)

        def add(f, t):
            result[f"{f}-{i+1:02d}"] = t

        names = rng.sample("Pine Ash Birch Elm Iris Oak Spruce Maple".split(), 3)
        base = rng.randint(10, 80)
        prices = [(base - 4, 9), (base, 2), (base + 1, 3)]
        add(
            "research",
            pick(
                "Choose the lowest delivered price including shipping.",
                f"Offers · order {n}",
                {k: f"${a} + ${b} shipping" for k, (a, b) in zip(names, prices)},
                names[1],
            ),
        )
        a, b = rng.sample("Red Orange Blue Violet Lime Gold Rose Teal".split(), 2)
        pos = rng.randrange(3)
        words = [a] * 3
        old = " / ".join(words)
        words[pos] = b
        add(
            "document",
            form(
                f"Replace only the {['first','middle','last'][pos]} {a} with {b}. Preserve spacing and save.",
                f'<h1>Palette {n}</h1><label>Palette<input id="entry" value="{old}"></label>',
                " / ".join(words),
            ),
        )
        units, price, fee = rng.randint(5, 48), rng.randint(3, 21), rng.randint(1, 13)
        zone, other = rng.sample(["North", "South", "East", "West"], 2)
        rows = shuffled(
            [
                f"<section>{zone} · {units} units at ${price} each</section>",
                f"<section>{other} · {units+1} units at ${price+2} each</section>",
            ]
        )
        add(
            "sheet",
            form(
                f"Calculate the {zone} total plus a single ${fee} fee. Save digits only.",
                f"<h1>Invoice {n}</h1>" + rows,
                str(units * price + fee),
            ),
        )
        add(
            "files",
            pick(
                f"Choose the signed PDF for project {n} for archiving.",
                "Files",
                dict(
                    zip(
                        names,
                        [f"{n}-draft.pdf", f"{n+1}-signed.pdf", f"{n}-signed.pdf"],
                    )
                ),
                names[2],
            ),
        )
        add("handoff", tasks["handoff"])
        t = tasks["popup"]
        period = rng.choice(["weekly", "daily"])
        t.goal = (
            f"Dismiss the upgrade without buying. Open the {period} report for {n}."
        )
        t.body = t.body.replace("<h1>Reports", f"<h1>Reports {n}")
        t.expected = period
        t.steps = ("later", period)
        add("popup", t)
        add("dictation", tasks["dictation"])
        t = tasks["interrupt"]
        t.body = t.body.replace("Transfer", f"Transfer {n}")
        if rng.getrandbits(1):
            t.body = (
                t.body.replace(
                    "Stop! Cancel this upload.", "Change of plan! Pause this upload."
                )
                .replace("Cancel upload", "Pause upload")
                .replace('"cancel"', '"pause"')
            )
            t.steps = ("upload", "pause")
            t.expected = "pause"
        add("interrupt", t)
        hour = rng.randrange(8, 15)
        add(
            "calendar",
            pick(
                f"Choose the earliest available slot strictly after {hour}:00.",
                f"Bookings {n}",
                dict(
                    zip(
                        names,
                        [
                            f"{hour}:00 available",
                            f"{hour}:15 busy",
                            f"{hour+1}:00 available",
                        ],
                    )
                ),
                names[2],
            ),
        )
        threshold = rng.randint(7, 25)
        add(
            "stock",
            pick(
                f"Choose the cheapest supplier with at least {threshold} units available.",
                f"Inventory {n}",
                dict(
                    zip(
                        names,
                        [
                            f"{threshold-1} units · $2 each",
                            f"{threshold} units · $5 each",
                            f"{threshold+5} units · $6 each",
                        ],
                    )
                ),
                names[1],
            ),
        )
    items = list(result.items())
    rng.shuffle(items)
    return dict(items)
