"""Refusals the user is told about. Everything else is a fault and answers 500."""


class Refusal(Exception):
    status = '400 Bad Request'

    def __init__(self, message: str):
        super().__init__(message)
        self.message = message


class NotFound(Refusal):
    status = '404 Not Found'


class Conflict(Refusal):
    status = '409 Conflict'


def whole_number(text: str, what: str) -> int:
    try:
        return int(text)
    except ValueError:
        raise Refusal(f'{what} must be a whole number') from None
