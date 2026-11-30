#pragma once
#include <QJsonArray>
#include <QJsonObject>
#include <QPair>
#include <QString>
#include <QVector>

namespace I18n {
void init();                       // reads i18n.json and catalog.json from the resources
void setLang(const QString& l);
bool rtl();                        // right-to-left layout (Arabic, Urdu)
bool ar();                         // Arabic data labels (module/field names exist in English and Arabic only)
QVector<QPair<QString, QString>> languages();   // code, name in its own language
QString lang();
QString t(const QString& key);
QString t1(const QString& key, const QString& token, const QString& value);   // t1("home.hello", "name", "Ali")
QString name(const QJsonObject& o);
QJsonArray modules();
QJsonArray visibleModules();
}
