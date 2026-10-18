"""Independent offline oracle for gross reinvestment at each event close.

Cash amounts are per share held immediately before the action. A same-session
split and distribution must be supplied as one combined action in those units.
This convention does not model withholding taxes, fees or net total-return indexes.
"""
from datetime import date, datetime, timezone
from decimal import Decimal, InvalidOperation, localcontext
import re


def _number(value, *, positive=False):
    try:
        result = Decimal(str(value))
    except (InvalidOperation, ValueError):
        raise ValueError("Invalid reference number") from None
    if not result.is_finite() or result < 0 or result > Decimal("1e28") or positive and (result == 0 or result < Decimal("1e-28")):
        raise ValueError("Reference numbers must be finite with the declared sign")
    return result


def _instant(value):
    try:
        result = datetime.fromisoformat(value.replace("Z", "+00:00"))
    except (ValueError, TypeError, AttributeError):
        raise ValueError("Invalid reference timestamp") from None
    if result.tzinfo is None:
        raise ValueError("Reference timestamps require an explicit UTC offset")
    return result.astimezone(timezone.utc)


def _source(source, cutoff, known_by):
    if not isinstance(source, dict) or not isinstance(source.get("VersionId"), str) or not source["VersionId"].strip():
        raise ValueError("Reference source version is required")
    if not re.fullmatch(r"[0-9a-f]{64}", str(source.get("ContentSha256", ""))):
        raise ValueError("Reference source SHA-256 is required")
    published = _instant(source.get("PublishedAtUtc"))
    captured = _instant(source.get("CapturedAtUtc"))
    if published > cutoff or captured > known_by or captured < published:
        raise ValueError("Reference source is outside the declared knowledge window")


def verify_return_reference(document):
    """Compare adjusted ratios against separately sourced raw closes/actions.

    Input prices must share InstrumentId/Currency declared at document scope.
    Every interval is checked so offsetting errors cannot cancel at the endpoints.
    Missing evidence is an error; a valid but disagreeing series returns Accepted=false.
    """
    try:
        return _verify(document)
    except (KeyError, TypeError, IndexError, InvalidOperation, OverflowError) as error:
        raise ValueError("Incomplete or invalid financial reference document") from error


def _verify(document):
    if document["Convention"] != "ReinvestGrossAtEventClose-v1":
        raise ValueError("Unsupported reinvestment convention")
    if not isinstance(document["InstrumentId"], str) or not document["InstrumentId"].strip():
        raise ValueError("Stable instrument identity is required")
    currency = document["Currency"]
    if not re.fullmatch(r"[A-Z]{3}", currency):
        raise ValueError("Explicit ISO currency is required")
    cutoff, known_by = _instant(document["CutoffUtc"]), _instant(document["KnownByUtc"])
    absolute = _number(document["AbsoluteTolerance"])
    relative = _number(document["RelativeTolerance"])
    prices = document["Prices"]
    if not 2 <= len(prices) <= 100000 or len(document["Actions"]) > 100000:
        raise ValueError("Invalid bounded reference window")
    sessions = [date.fromisoformat(row["Session"]) for row in prices]
    if sessions != sorted(set(sessions)) or sessions[-1] > cutoff.date():
        raise ValueError("Reference sessions must be unique, ordered and no later than cutoff")
    for row in prices:
        _source(row["Source"], cutoff, known_by)
        _source(row["AdjustedSource"], cutoff, known_by)
        _number(row["Close"], positive=True)
        _number(row["AdjustedClose"], positive=True)
    actions = {}
    for action in document["Actions"]:
        session = date.fromisoformat(action["ExSession"])
        if session not in sessions[1:] or session in actions:
            raise ValueError("Each action must align with one price interval; combine same-session events explicitly")
        _source(action["Source"], cutoff, known_by)
        split = _number(action["SplitRatio"], positive=True)
        cash = _number(action["CashPerOldShare"])
        fx = _number(action["CashFxToPriceCurrency"], positive=True)
        if not re.fullmatch(r"[A-Z]{3}", action["CashCurrency"]):
            raise ValueError("Invalid cash currency")
        if action["CashCurrency"] != currency:
            _source(action.get("FxSource"), cutoff, known_by)
        elif fx != 1:
            raise ValueError("Same-currency cash must have unit FX")
        actions[session] = split, cash, fx
    intervals = []
    with localcontext() as context:
        context.prec = 40
        expected_growth = actual_growth = Decimal(1)
        for previous, current, session in zip(prices, prices[1:], sessions[1:]):
            split, cash, fx = actions.get(session, (Decimal(1), Decimal(0), Decimal(1)))
            expected = (split * _number(current["Close"]) + cash * fx) / _number(previous["Close"])
            actual = _number(current["AdjustedClose"]) / _number(previous["AdjustedClose"])
            accepted = abs(actual - expected) <= absolute + relative * abs(expected)
            expected_growth *= expected
            actual_growth *= actual
            intervals.append({"Session": session.isoformat(), "ExpectedGrossReturn": str(expected),
                              "ActualGrossReturn": str(actual), "Accepted": accepted})
    return {"Convention": document["Convention"], "InstrumentId": document["InstrumentId"], "Currency": currency,
            "Accepted": all(row["Accepted"] for row in intervals), "Intervals": intervals,
            "ExpectedGrowth": str(expected_growth), "ActualGrowth": str(actual_growth),
            "Scope": "Supplied reference window only; source authenticity and inventory completeness require qualification"}
