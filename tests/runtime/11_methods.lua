local account = {balance = 100}
function account:deposit(amount)
    self.balance = self.balance + amount
    return self.balance
end
print(account:deposit(50))
print(account.balance)
