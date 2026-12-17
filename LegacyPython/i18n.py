"""UI translations and per-user language preferences."""
import json
import os
import re
from pathlib import Path
import tkinter as tk

PAIRS = """Polygon colours|Цвета полигонов
Colour scheme|Цветовая схема
Add folder files to map|Добавить файлы папки на карту
Rename file…|Переименовать файл…
Delete file…|Удалить файл…
Delete this file permanently?|Удалить этот файл безвозвратно?
File deleted:|Файл удалён:
Change extension|Изменить расширение
New file name:|Новое имя файла:
A file with this name already exists.|Файл с таким именем уже существует.
File renamed. Update F; references to this file in the sector.|Файл переименован. Обновите ссылки F; на него в секторе.
Apply the selected colour scheme?|Применить выбранную цветовую схему?
Restore default colour scheme|Вернуть стандартную цветовую схему
View|Просмотр
Edit|Редактирование
Edit vertices|Редактировать вершины
Delete vertex|Удалить вершину
Delete vertex or selected chain|Удалить вершину или выделенную цепочку
Ctrl+click: select chain between // separators|Ctrl+щелчок: выделить цепочку между разделителями //
A polygon must retain at least three vertices.|В полигоне должно остаться минимум три вершины.
Vertex deletion is supported for lines and polygons.|Удаление вершин доступно для линий и полигонов.
Satellite imagery|Спутниковые снимки
Shapes|Фигуры
Click an edge or inside a polygon to insert a vertex.|Нажмите на ребро или внутри полигона, чтобы добавить вершину.
Vertex inserted.|Вершина добавлена.
Autosave|Автосохранение
Save|Сохранить
Close|Закрыть
Rotate object…|Повернуть объект…
Clockwise rotation to apply (°):|Повернуть на угол по часовой стрелке (°):
Add text|Добавить
Click the map to place text.|Нажмите на карту, чтобы разместить текст.
HEX colours are not allowed in GEO. Use a named colour from DEFINE.|HEX-цвета недопустимы в GEO. Используйте именованный цвет из DEFINE.
Choose a DEFINE colour or enter HEX as #RRGGBB.|Выберите цвет из DEFINE или введите HEX в формате #RRGGBB.
Workspace layout|Панели
Show file structure|Показать структуру файлов
Text and map|Текст и карта
Text editor only|Только текстовый редактор
Map only|Только карта
Rotation (°):|Поворот (°):
Supported files|Поддерживаемые файлы
PLF and TXT formats are not recommended. Use a supported sector format such as TFL or GEO.|Форматы PLF и TXT не рекомендуются. Используйте формат сектора, например TFL или GEO.
Optimize selected text|Упростить выбранный текст
Select a text object first.|Сначала выделите надпись целиком.
Transform object|Переместить / повернуть / изменить размер
Drag the object to move; bottom-right handle to resize; top handle to rotate. Esc cancels.|Перетащите объект для перемещения; правый нижний маркер — размер, верхний — вращение. Esc — отмена.
Circle|Круг
Square|Квадрат
Rectangle|Прямоугольник
Draw text|Рисовать текст
Text (English or Russian):|Текст (на русском или английском):
Text height:|Высота текста:
Dimensions / arc…|Размеры / дуга…
Radius…|Радиус…
Radius:|Радиус:
Figure format|Формат фигуры
m = metres; ft = feet; NM = nautical miles|m — метры; ft — футы; NM — морские мили
Units|Единицы
Centre / first corner (latitude; longitude)|Центр / первый угол (широта; долгота)
Width / square side:|Ширина / сторона квадрата:
Height:|Высота:
Start bearing (°):|Начальный угол (°):
End bearing (°):|Конечный угол (°):
Arc start (latitude; longitude)|Начало дуги (широта; долгота)
Arc end (latitude; longitude)|Конец дуги (широта; долгота)
Full circle|Полная окружность
Arc by bearings|Дуга по углам
Arc by coordinates|Дуга по координатам
Bearings: 0° north, 90° east; clockwise. TFL closes an arc with a chord; GEO leaves it open.|Углы: 0° — север, 90° — восток; по часовой стрелке. В TFL дуга замыкается хордой, в GEO остаётся открытой.
Enter finite numbers.|Введите конечные числа.
Enter one coordinate pair.|Введите одну пару координат.
Arc endpoints must be equally distant from the centre.|Начало и конец дуги должны быть на одинаковом расстоянии от центра.
Dimensions must be positive.|Размеры должны быть положительными.
Figure is outside map bounds.|Фигура выходит за границы карты.
Draw|Нарисовать
Draw circle|Рисовать круг
Draw square|Рисовать квадрат
Draw rectangle|Рисовать прямоугольник
Resize circle|Изменить радиус круга
Radius (m)…|Радиус (м)…
Radius (m):|Радиус (м):
Click the centre or first corner, then the edge or opposite corner.|Нажмите на центр или первый угол, затем на край или противоположный угол.
Select a circle vertex or click the centre of a new circle first.|Выберите вершину круга или сначала укажите центр нового круга.
Select a circle created with the circle tool.|Выберите круг, созданный инструментом рисования круга.
Choose a different edge or corner.|Укажите другой край или угол.
Map settings|Настройки карты
Coordinate converter|Перевести координаты
Default polygon colour|Цвет полигона по умолчанию
TFL polygons become closed GEO contours.|Полигоны TFL преобразуются в замкнутые контуры GEO.
GEO segments are joined into polygons; comments and colour changes separate chains.|Отрезки GEO собираются в полигоны; комментарии и смена цвета разделяют цепочки.
Source system|Исходная система
Choose system|Выберите систему
Format is detected automatically; choose the source datum.|Формат определяется автоматически; выберите систему координат.
Detected format:|Распознанный формат:
Choose WGS-84 or PZ-90.11: the datum cannot be inferred from numbers alone.|Выберите WGS-84 или ПЗ-90.11: по самим числам систему определить нельзя.
Points:|Точек:
Satellite preview unavailable; point positions remain visible.|Спутниковый снимок недоступен; положение точек показано.
Ellipsoidal height (m)|Высота над эллипсоидом (м)
One pair per line: latitude; longitude. Decimal degrees or DMS.|Одна пара на строку: широта; долгота. Десятичные градусы или градусы/минуты/секунды.
Input coordinates|Исходные координаты
Aurora coordinates|Координаты Aurora
Convert|Перевести
Copy result|Скопировать результат
Insert into editor|Вставить в редактор
PZ-90.11 → WGS-84 (G1150): no epoch correction; height defaults to 0 m.|ПЗ-90.11 → WGS-84 (G1150): без поправки на эпоху; высота по умолчанию 0 м.
Find|Найти
Find and replace|Найти и заменить
Find and replace in selection|Найти и заменить в выбранном диапазоне
Select text in the editor first.|Сначала выделите текст в редакторе.
Replace with:|Заменить на:
Replacements:|Замен выполнено:
Project is saving…|Проект сохраняется…
Project saved|Проект сохранён
Project not saved|Проект не сохранён
Unsaved changes|Есть несохранённые изменения
Satellite contrast|Контраст спутниковых снимков
Reset contrast|Сбросить контраст
Pan|Перемещение
Draw line|Линия
Draw polygon|Полигон
Add named point|Добавить именованную точку
Insert vertex on line or polygon|Вставить вершину в линию или полигон
Point name:|Название точки:
Point name (optional; blank = automatic):|Название точки или стоянки (необязательно; пустое поле — автоматическое имя):
Save point|Сохранить точку
Drawing colour|Цвет объекта
Finish drawing|Завершить
Undo vertex|Убрать вершину
Cancel drawing|Отменить
Save drawn geometry|Сохранить нарисованный объект
Add at least three vertices for a polygon or two for a line.|Добавьте минимум три вершины для полигона или две для линии.
Some satellite tiles could not be loaded. Check your internet connection.|Не удалось загрузить часть спутниковых снимков. Проверьте подключение к интернету.
Install Pillow to enable satellite editing: python -m pip install Pillow|Для редактирования по спутниковым снимкам установите Pillow: python -m pip install Pillow
Show vertices|Показывать вершины
Insert template|Вставить шаблон
Open full sector|Открыть полный сектор
Open single file|Открыть один файл
Create file|Создать файл
Create folder|Создать папку
Create file here|Создать файл здесь
Create folder here|Создать папку здесь
Add selected to map|Добавить выбранные на карту
Map layers · double-click to open|Слои карты · двойной щелчок: открыть
File|Файл
Visible|Виден
Display|Отображение
Auto|Авто
Points|Точки
Lines|Линии
Polygon|Полигон
No geometry|Нет геометрии
Current file display|Отображение текущего файла
Add files to map…|Добавить файлы на карту…
Show / hide layer|Показать / скрыть слой
Remove selected layers|Убрать выбранные слои
Search|Поиск
Check syntax|Проверить синтаксис
Check entire sector|Проверить весь сектор
File problems|Проблемы файла
Fix automatically|Исправить автоматически
Fit map|Карта целиком
Zoom to coordinate at text cursor|Приблизить к координате курсора в тексте
Open a sector or file to begin.|Откройте сектор или отдельный файл.
Unsaved changes|Несохранённые изменения
Save changes before continuing?|Сохранить изменения перед продолжением?
Open file|Открытие файла
Aurora sector|Сектор Aurora
All files|Все файлы
Open Aurora sector|Открыть сектор Aurora
Files not found|Файлы не найдены
⚠  The application could not find the following files|⚠  Программа не нашла следующие файлы
Check that these files exist and verify paths in the .isc file. Other sector files were loaded.|Проверьте наличие файлов и пути в .isc. Остальные файлы сектора загружены.
OK|Понятно
Files for the map|Файлы для карты
Map layers|Слои карты
Yes|Да
No|Нет
Open in editor|Открыть в редакторе
Hide on map|Скрыть на карте
Show on map|Показать на карте
Remove from map|Убрать с карты
Copy path|Копировать путь
Syntax check|Проверка синтаксиса
Show selected|Показать выбранные
Hide selected|Скрыть выбранные
Remove selected from map|Убрать выбранные с карты
Display mode is fixed by the file format|Режим задан форматом файла
Sector problems|Проблемы сектора
Line|Строка
Problem|Проблема
Open an .isc sector first.|Сначала откройте сектор .isc.
Enter a name without a path or invalid characters.|Введите имя без пути и недопустимых символов.
File conflict|Конфликт файла
Not saved: another application changed or deleted the file. Your edits remain in the editor.|Не сохранено: файл изменён или удалён другой программой. Правки остаются в редакторе.
Another application changed this file. Save a copy with Ctrl+Shift+S or copy your edits before reopening it.|Файл изменён другой программой. Сохраните копию через Ctrl+Shift+S или скопируйте правки перед повторным открытием.
Save file|Сохранение файла
Create a file in the sector or choose a path with Ctrl+S to enable autosave.|Создайте файл в секторе или выберите путь через Ctrl+S для автосохранения.
New file|Новый файл
Search text:|Текст для поиска:
No matches found|Совпадений нет
Point name:|Название точки:
Use Latin letters, digits, _ or -.|Используйте латинские буквы, цифры, _ или -.
Open a .fix file or create a [FIXES] section.|Откройте файл .fix или создайте секцию [FIXES].
No coordinates in visible layers|Нет координат в видимых слоях
These files contain distant areas. Place the cursor on coordinates and use Zoom to coordinate.|В файлах есть удалённые участки. Установите курсор на координаты и нажмите приближение.
Add the current file to map layers and enable its visibility.|Добавьте текущий файл в слои карты и включите отображение.
Place the cursor on a coordinate line in the editor.|Установите курсор на строку с координатами.
The coordinate changed; the map was refreshed. Select the point again.|Координата изменилась, карта обновлена. Выберите точку снова.
ICAO|ICAO
4-character airport identifier|4-символьный код аэродрома
Elevation|Высота аэродрома
feet; empty or 0 allowed|футы; допускается пустое поле или 0
Transition altitude|Высота перехода
Latitude|Широта
Longitude|Долгота
e.g. N057.10.06.000|например N057.10.06.000
e.g. E065.18.58.000|например E065.18.58.000
Airport name|Название аэродрома
required; up to 50 characters|обязательно; до 50 символов
Hide flag|Скрытие
optional: 1 = Hide, 2 = Show|необязательно: 1 = скрыть, 2 = показать
Type|Тип
optional: 0 Airport, 1 Helipad, 2 Military, 3 Private, 4 Uncontrolled|необязательно: 0 аэродром, 1 вертодром, 2 военный, 3 частный, 4 неконтролируемый
A polygon requires at least three vertices|Полигон должен содержать минимум три вершины
Invalid section header|Некорректный заголовок секции
Invalid colour: expected HEX or RGB components in the range 0–255|Некорректный цвет: ожидается HEX или RGB с компонентами 0–255
A file name is required after F;|После F; необходимо имя файла
Expected T; for a track or L; for a label|Ожидается T; для линии или L; для подписи
Stroke width must be a non-negative number|Ширина обводки должна быть неотрицательным числом
A polygon header is required before its vertices|Перед вершинами нужен заголовок полигона
A data row must end with a semicolon|Строка данных должна заканчиваться точкой с запятой
Latitude and longitude are reversed or out of range|Широта и долгота перепутаны или выходят за диапазон
Conflicting hemisphere indicators|Противоречивые обозначения полушария
Use either a sign or a hemisphere indicator, not both|Используйте знак или полушарие, а не оба одновременно
Invalid compact coordinate|Неверная компактная координата
Decimal minutes cannot be combined with seconds|Дробные минуты нельзя использовать вместе с секундами
Unknown coordinate format|Неизвестный формат координаты
Minutes and seconds must be less than 60|Минуты и секунды должны быть меньше 60
Coordinate out of range|Координата вне допустимого диапазона
Airport identifier must contain four letters or digits|Код аэродрома должен содержать четыре буквы или цифры
Airport name is required|Название аэродрома обязательно
Airport name must not exceed 50 characters|Название аэродрома не должно превышать 50 символов
Hide flag: use 1 (Hide) or 2 (Show)|Скрытие: 1 — скрыть, 2 — показать
Airport type must be between 0 and 4|Тип аэродрома должен быть от 0 до 4
Binary file or UTF-16|Бинарный файл или UTF-16
Binary file or UTF-16; UTF-8 and Windows-1251 are supported.|Бинарный файл или UTF-16; поддерживаются UTF-8 и Windows-1251.
"""
TRANSLATIONS = dict(line.split('|',1) for line in PAIRS.splitlines() if '|' in line)
FRAGMENTS = {'Problems: ':'Проблемы: ', 'Selected layers display: ':'Отображение выбранных слоёв: ',
'Sector: ':'Сектор: ', ' · files loaded: ':' · загружено файлов: ', ' · unavailable references: ':' · недоступных ссылок: ',
'File not found: ':'Файл не найден: ', 'Could not read file: ':'Не удалось прочитать файл: ',
'Name in folder ':'Имя в папке ', 'File created: ':'Создан файл: ', 'Folder created: ':'Создана папка: ',
' · add an F; reference to the appropriate .isc section to include it in Aurora':' · для включения в Aurora добавьте ссылку F; в подходящую секцию .isc',
'Saved: ':'Сохранено: ', 'Not saved: ':'Не сохранено: ', ' · .bak backup':' · резервная копия .bak',
'Zoomed to: ':'Приближено: ', ' · line ':' · строка ', 'Line ':'Строка ',
'⚠ Syntax warning · Line ':'⚠ Ошибка синтаксиса · Строка ',
'Missing required field: ':'Отсутствует обязательное поле: ', 'Reference point not found: ':'Опорная точка не найдена: ',
'Latitude: ':'Широта: ', 'Longitude: ':'Долгота: ', 'latitude':'широта','longitude':'долгота',
'Elevation must be a number in feet, empty, or 0':'Высота аэродрома должна быть числом в футах, пустым полем или 0',
'Transition altitude must be a number in feet, empty, or 0':'Высота перехода должна быть числом в футах, пустым полем или 0'}

class Language:
    def __init__(self, path=None):
        self.path = Path(path) if path else Path(os.environ.get('APPDATA', str(Path.home()))) / 'AuroraSectorEditor' / 'settings.json'
        try:
            self.settings = json.loads(self.path.read_text(encoding='utf-8'))
            if not isinstance(self.settings,dict): self.settings={}
        except (OSError, ValueError): self.settings={}
        self.code = self.settings.get('language','en')
        if self.code not in ('en','ru'): self.code='en'
        self.variables=[]
    def translate(self, text):
        text=str(text)
        if self.code=='en': return text
        if text in TRANSLATIONS: return TRANSLATIONS[text]
        duplicate=re.fullmatch(r'Duplicate section (\[.*\]); first declared on line (\d+)',text)
        if duplicate:
            return f'Раздел {duplicate[1]} повторяется; впервые объявлен в строке {duplicate[2]}'
        if ': ' in text:
            prefix,rest=text.split(': ',1)
            if prefix in ('Latitude','Longitude'):
                return TRANSLATIONS[prefix]+': '+self.translate(rest)
        for source,target in sorted(FRAGMENTS.items(),key=lambda p:-len(p[0])):
            text=text.replace(source,target)
        return text
    def english(self,text):
        return next((key for key,value in TRANSLATIONS.items() if value==text),text)
    def save(self,code):
        self.path.parent.mkdir(parents=True,exist_ok=True)
        self.settings['language']=code
        temporary=self.path.with_suffix('.tmp')
        temporary.write_text(json.dumps(self.settings,ensure_ascii=False,indent=2),encoding='utf-8')
        temporary.replace(self.path)
        self.code=code
    def refresh_variables(self):
        for variable in self.variables:
            variable.set(variable.source)

class LocalizedStringVar(tk.StringVar):
    def __init__(self, language, *args, **kwargs):
        self.language=language
        self.source=kwargs.get('value','')
        kwargs['value']=language.translate(self.source)
        super().__init__(*args,**kwargs)
        language.variables.append(self)
    def set(self,value):
        self.source=str(value)
        super().set(self.language.translate(value))
